using System.Collections.Immutable;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoundSeal.Analyzers;

/// <summary>Requires XML documentation on source types and their declared public methods.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class XmlDocumentationAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor MissingDocumentation = new(
        "SS0001", "Missing XML documentation", "Add XML documentation to '{0}'",
        "Documentation", DiagnosticSeverity.Error, isEnabledByDefault: true);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(MissingDocumentation);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType, SymbolKind.Method);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var symbol = context.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.DeclaringSyntaxReferences.IsEmpty)
        {
            return;
        }

        if (symbol is IMethodSymbol method)
        {
            if (method.DeclaredAccessibility != Accessibility.Public ||
                method.MethodKind is not (MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion))
            {
                return;
            }

            if (method.PartialImplementationPart is { } implementation && HasDocumentation(implementation, context.CancellationToken))
            {
                return;
            }
        }

        if (!HasDocumentation(symbol, context.CancellationToken))
        {
            context.ReportDiagnostic(Diagnostic.Create(MissingDocumentation, symbol.Locations[0], symbol.ToDisplayString()));
        }
    }

    private static bool HasDocumentation(ISymbol symbol, CancellationToken cancellationToken) =>
        !string.IsNullOrWhiteSpace(symbol.GetDocumentationCommentXml(cancellationToken: cancellationToken));
}
