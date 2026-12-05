using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Spar.Generator;

/// <summary>
/// Shows page security problems at their locations as you type (plan section 3b; SPAR101–SPAR109), from the analysis
/// the generator and the client step use: a <c>ContentSecurity</c> or <c>Permissions</c> call the build cannot read
/// where it sits, and, in each <c>SparApplication.Create</c> configuration, values that are not constants, shapes the
/// build cannot read, and sources the policy refuses; and the window colours the page's theme style needs (SPAR106).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PageSecurityAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        Descriptors.NotDirectlyInCreate,
        Descriptors.NotConstant,
        Descriptors.UnsupportedShape,
        Descriptors.InvalidValue,
        Descriptors.NonceWithInlineStyles,
        Descriptors.WindowColours,
        Descriptors.WindowKinds,
        Descriptors.BackendActions,
        Descriptors.TrayIcon,
        Descriptors.Registration,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            // Only an app's Program.cs configures Spar: a library or a test project may call the builder freely.
            var isApp = new System.Lazy<bool>(() => PageSecurityAnalysis.IsApp(start.Compilation, start.CancellationToken), isThreadSafe: true);
            start.RegisterSyntaxNodeAction(node => Analyze(node, isApp), SyntaxKind.InvocationExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, System.Lazy<bool> isApp)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax access)
        {
            return;
        }

        switch (access.Name.Identifier.ValueText)
        {
            case "Create" when PageSecurityAnalysis.IsCreate(invocation, context.SemanticModel, context.CancellationToken):
                foreach (var problem in PageSecurityAnalysis.Read(invocation, context.SemanticModel, context.CancellationToken).Problems)
                {
                    context.ReportDiagnostic(problem);
                }

                foreach (var problem in WindowColorsAnalysis.Read(invocation, context.SemanticModel, context.CancellationToken).Problems)
                {
                    context.ReportDiagnostic(problem);
                }

                foreach (var problem in WindowKindsAnalysis.Read(invocation, context.SemanticModel, context.CancellationToken).Problems)
                {
                    context.ReportDiagnostic(problem);
                }

                foreach (var problem in ActionsAnalysis.Read(invocation, context.SemanticModel, context.CancellationToken).Problems)
                {
                    context.ReportDiagnostic(problem);
                }

                foreach (var problem in RegistrationAnalysis.Read(invocation, context.SemanticModel, context.CancellationToken).Problems)
                {
                    context.ReportDiagnostic(problem);
                }

                break;
            case "Background" when isApp.Value:
                if (WindowColorsAnalysis.MisplacedCall(invocation, context.SemanticModel, context.CancellationToken) is { } colours)
                {
                    context.ReportDiagnostic(colours);
                }

                break;
            case "Window" when isApp.Value:
                if (WindowKindsAnalysis.MisplacedCall(invocation, context.SemanticModel, context.CancellationToken) is { } kind)
                {
                    context.ReportDiagnostic(kind);
                }

                break;
            case "Action" when isApp.Value:
                if (ActionsAnalysis.MisplacedCall(invocation, context.SemanticModel, context.CancellationToken) is { } action)
                {
                    context.ReportDiagnostic(action);
                }

                break;
            case "Icon" when isApp.Value:
                // One call at a time: two calls naming different files are the client step's report, which sees them all.
                string? first = null;
                if (TrayIconAnalysis.Problem(invocation, context.SemanticModel, context.CancellationToken, ref first) is { } icon)
                {
                    context.ReportDiagnostic(icon);
                }

                break;
            case "DeepLinks" or "FileTypes" or "Notifications" when isApp.Value:
                if (RegistrationAnalysis.MisplacedCall(invocation, context.SemanticModel, context.CancellationToken) is { } registration)
                {
                    context.ReportDiagnostic(registration);
                }

                break;
            case "ContentSecurity" or "Permissions" when isApp.Value:
                if (PageSecurityAnalysis.MisplacedCall(invocation, context.SemanticModel, context.CancellationToken) is { } misplaced)
                {
                    context.ReportDiagnostic(misplaced);
                }

                break;
        }
    }
}
