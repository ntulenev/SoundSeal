using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoundSeal.Analyzers;

/// <summary>Requires typed options outside the application's dependency registration.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigurationBoundaryAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(_configurationOutsideComposition);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(Register);
    }

    private static void Register(CompilationStartAnalysisContext context)
    {
        var configuration = context.Compilation.GetTypeByMetadataName(
            "Microsoft.Extensions.Configuration.IConfiguration");
        if (configuration is null)
        {
            return;
        }

        bool IsConfiguration(ITypeSymbol type) =>
            SymbolEqualityComparer.Default.Equals(type, configuration) ||
            (type is INamedTypeSymbol named &&
                named.AllInterfaces.Contains(configuration, SymbolEqualityComparer.Default));

        context.RegisterSymbolAction(action =>
        {
            switch (action.Symbol)
            {
                case IMethodSymbol method:
                    foreach (var parameter in method.Parameters.Where(p => IsConfiguration(p.Type)))
                    {
                        Report(action, parameter);
                    }

                    break;
                case IFieldSymbol { IsImplicitlyDeclared: false } field when IsConfiguration(field.Type):
                    Report(action, field);
                    break;
                case IPropertySymbol property when IsConfiguration(property.Type):
                    Report(action, property);
                    break;
            }
        }, SymbolKind.Method, SymbolKind.Field, SymbolKind.Property);

        context.RegisterOperationAction(action =>
        {
            if (action.Operation.Type is { } type && IsConfiguration(type))
            {
                action.ReportDiagnostic(Diagnostic.Create(_configurationOutsideComposition,
                    action.Operation.Syntax.GetLocation()));
            }
        }, OperationKind.PropertyReference, OperationKind.Invocation, OperationKind.ObjectCreation);
    }

    private static void Report(SymbolAnalysisContext context, ISymbol symbol)
    {
        if (symbol.Locations.FirstOrDefault(location => location.IsInSource) is { } location)
        {
            context.ReportDiagnostic(Diagnostic.Create(_configurationOutsideComposition, location));
        }
    }

    private static readonly DiagnosticDescriptor _configurationOutsideComposition = new(
        "SS0009", "Use typed options for configuration",
        "Keep raw configuration in the composition root and inject IOptions<T> into consumers",
        "DependencyInjection", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
