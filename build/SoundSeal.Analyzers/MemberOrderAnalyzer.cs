using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoundSeal.Analyzers;

/// <summary>Requires methods and constructors before fields in each handwritten type declaration.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MemberOrderAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(_fieldsFollowMethods);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration,
            SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration, SyntaxKind.InterfaceDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var members = ((TypeDeclarationSyntax)context.Node).Members;
        var hasLaterMethod = false;
        for (var index = members.Count - 1; index >= 0; index--)
        {
            switch (members[index])
            {
                case BaseMethodDeclarationSyntax:
                    hasLaterMethod = true;
                    break;
                case FieldDeclarationSyntax field when hasLaterMethod:
                    context.ReportDiagnostic(Diagnostic.Create(_fieldsFollowMethods, field.GetLocation()));
                    break;
            }
        }
    }

    private static readonly DiagnosticDescriptor _fieldsFollowMethods = new(
        "SS0003", "Place methods before fields", "Move this field after the type's methods and constructors",
        "Readability", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
