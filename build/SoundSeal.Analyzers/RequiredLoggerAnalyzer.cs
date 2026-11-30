using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoundSeal.Analyzers;

/// <summary>Requires explicit logger dependencies and rejects built-in no-op loggers.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RequiredLoggerAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(_requiredLogger, _validateLogger, _noNullLogger);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(CheckLoggerParameter, SyntaxKind.Parameter);
        context.RegisterSyntaxNodeAction(CheckNoOpLogger, SyntaxKind.IdentifierName, SyntaxKind.GenericName);
        context.RegisterSyntaxNodeAction(CheckResolution, SyntaxKind.InvocationExpression);
    }

    private static void CheckLoggerParameter(SyntaxNodeAnalysisContext context)
    {
        var syntax = (ParameterSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(syntax, context.CancellationToken) is not IParameterSymbol parameter
            || !IsLogger(parameter.Type))
        {
            return;
        }

        if (syntax.Default is not null || parameter.NullableAnnotation != NullableAnnotation.NotAnnotated)
        {
            context.ReportDiagnostic(Diagnostic.Create(_requiredLogger, syntax.GetLocation(), parameter.Name));
            return;
        }

        var owner = syntax.Parent?.Parent;
        if (owner is BaseMethodDeclarationSyntax method &&
            (method.Body is not null || method.ExpressionBody is not null) &&
            !HasGuard(context, method, parameter))
        {
            context.ReportDiagnostic(Diagnostic.Create(_validateLogger, syntax.GetLocation(), parameter.Name));
        }
        else if (owner is TypeDeclarationSyntax)
        {
            context.ReportDiagnostic(Diagnostic.Create(_validateLogger, syntax.GetLocation(), parameter.Name));
        }
    }

    private static bool HasGuard(SyntaxNodeAnalysisContext context,
        BaseMethodDeclarationSyntax method, IParameterSymbol parameter)
    {
        if (method is ConstructorDeclarationSyntax { Initializer: { } initializer } &&
            context.SemanticModel.GetSymbolInfo(initializer, context.CancellationToken).Symbol is IMethodSymbol target &&
            !target.DeclaringSyntaxReferences.IsEmpty)
        {
            var arguments = initializer.ArgumentList.Arguments;
            for (var index = 0; index < arguments.Count; index++)
            {
                var argument = arguments[index];
                var destination = argument.NameColon is { } namedArgument
                    ? target.Parameters.FirstOrDefault(p => p.Name == namedArgument.Name.Identifier.ValueText)
                    : target.Parameters.ElementAtOrDefault(index);
                if (destination is { IsOptional: false, NullableAnnotation: NullableAnnotation.NotAnnotated } &&
                    IsLogger(destination.Type) &&
                    IsParameter(context, argument.Expression, parameter))
                {
                    return true;
                }
            }
        }

        if (method.Body is null)
        {
            return false;
        }

        foreach (var statement in method.Body.Statements)
        {
            if (statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } &&
                call.ArgumentList.Arguments.Count > 0 &&
                IsParameter(context, call.ArgumentList.Arguments[0].Expression, parameter) &&
                context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol is IMethodSymbol guard &&
                guard.Name == "ThrowIfNull" && guard.ContainingType.ToDisplayString() == "System.ArgumentNullException")
            {
                return true;
            }

            if (statement.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(name => name.Identifier.ValueText == parameter.Name && IsParameter(context, name, parameter)))
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsParameter(SyntaxNodeAnalysisContext context, ExpressionSyntax expression, IParameterSymbol parameter) =>
        SymbolEqualityComparer.Default.Equals(
            context.SemanticModel.GetSymbolInfo(expression, context.CancellationToken).Symbol, parameter);

    private static void CheckNoOpLogger(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not SimpleNameSyntax name ||
            name.Identifier.ValueText is not ("NullLogger" or "NullLoggerFactory" or "NullLoggerProvider"))
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol is INamedTypeSymbol type &&
            type.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Logging.Abstractions")
        {
            context.ReportDiagnostic(Diagnostic.Create(_noNullLogger, name.GetLocation()));
        }
    }

    private static void CheckResolution(SyntaxNodeAnalysisContext context)
    {
        var call = (InvocationExpressionSyntax)context.Node;
        if (call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetService" } &&
            context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol is IMethodSymbol method &&
            IsLogger(method.ReturnType))
        {
            context.ReportDiagnostic(Diagnostic.Create(_requiredLogger, call.GetLocation(), method.ReturnType.Name));
        }
    }

    private static bool IsLogger(ITypeSymbol type) =>
        type.Name == "ILogger" && type.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Logging";

    private static readonly DiagnosticDescriptor _requiredLogger = new(
        "SS0006", "Require a logger", "Supply a required non-null logger for '{0}'",
        "Reliability", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor _validateLogger = new(
        "SS0007", "Validate the logger", "Validate '{0}' with ArgumentNullException.ThrowIfNull before use",
        "Reliability", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor _noNullLogger = new(
        "SS0008", "Use an actual logger", "Pass an injected logger instead of using a built-in no-op logger",
        "Reliability", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
