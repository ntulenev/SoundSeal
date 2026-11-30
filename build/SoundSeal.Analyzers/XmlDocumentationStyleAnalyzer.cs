using System.Collections.Immutable;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace SoundSeal.Analyzers;

/// <summary>Checks the layout and parameter coverage of source XML documentation.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class XmlDocumentationStyleAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(_parameterDocumentation, _documentationLayout);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxTreeAction(Analyze);
    }

    private static void Analyze(SyntaxTreeAnalysisContext context)
    {
        var root = context.Tree.GetRoot(context.CancellationToken);
        var source = context.Tree.GetText(context.CancellationToken);
        var options = context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.Tree);
        var maxLength = options.TryGetValue("max_line_length", out var configuredLength)
            && int.TryParse(configuredLength, out var length) && length > 0 ? length : DEFAULT_LINE_LENGTH;

        foreach (var trivia in root.DescendantTrivia())
        {
            if (trivia.GetStructure() is not DocumentationCommentTriviaSyntax comment ||
                trivia.Token.Parent?.FirstAncestorOrSelf<MemberDeclarationSyntax>() is not { } member ||
                member.GetFirstToken() != trivia.Token)
            {
                continue;
            }

            CheckParameters(context, member, comment);
            CheckLayout(context, source, member, comment, maxLength);
        }
    }

    private static void CheckParameters(SyntaxTreeAnalysisContext context,
        MemberDeclarationSyntax member, DocumentationCommentTriviaSyntax comment)
    {
        var parameters = member switch
        {
            BaseMethodDeclarationSyntax method => (BaseParameterListSyntax)method.ParameterList,
            TypeDeclarationSyntax type => type.ParameterList,
            DelegateDeclarationSyntax del => del.ParameterList,
            IndexerDeclarationSyntax indexer => indexer.ParameterList,
            _ => null
        };

        if (parameters is null || comment.Content.OfType<XmlEmptyElementSyntax>()
            .Any(tag => tag.Name.LocalName.ValueText is "inheritdoc" or "include") ||
            comment.Content.OfType<XmlElementSyntax>()
            .Any(tag => tag.StartTag.Name.LocalName.ValueText == "inheritdoc"))
        {
            return;
        }

        var documented = comment.Content.OfType<XmlElementSyntax>()
            .Where(tag => tag.StartTag.Name.LocalName.ValueText == "param" &&
                tag.Content.Any(node => node is not XmlTextSyntax text ||
                    text.TextTokens.Any(token => !string.IsNullOrWhiteSpace(token.ValueText))))
            .SelectMany(tag => tag.StartTag.Attributes.OfType<XmlNameAttributeSyntax>())
            .Select(attribute => attribute.Identifier.Identifier.ValueText)
            .ToImmutableHashSet();

        foreach (var parameter in parameters.Parameters)
        {
            if (!documented.Contains(parameter.Identifier.ValueText))
            {
                context.ReportDiagnostic(Diagnostic.Create(_parameterDocumentation,
                    parameter.Identifier.GetLocation(), parameter.Identifier.ValueText));
            }
        }
    }

    private static void CheckLayout(SyntaxTreeAnalysisContext context,
        SourceText source, MemberDeclarationSyntax member,
        DocumentationCommentTriviaSyntax comment, int maxLength)
    {
        var declarationColumn = source.Lines.GetLinePosition(member.SpanStart).Character;
        var firstLine = source.Lines.GetLineFromPosition(comment.FullSpan.Start).LineNumber;
        var lastLine = source.Lines.GetLineFromPosition(comment.FullSpan.End - 1).LineNumber;
        for (var index = firstLine; index <= lastLine; index++)
        {
            var line = source.Lines[index];
            var text = line.ToString();
            var trimmed = text.TrimStart();
            if (text.Length > maxLength || text.Length - trimmed.Length != declarationColumn ||
                !(trimmed == "///" || trimmed.StartsWith("/// ", System.StringComparison.Ordinal)))
            {
                context.ReportDiagnostic(Diagnostic.Create(_documentationLayout,
                    Location.Create(context.Tree, line.Span), maxLength));
            }
        }

        foreach (var element in comment.Content.OfType<XmlElementSyntax>())
        {
            var opening = source.Lines.GetLineFromPosition(element.StartTag.Span.End);
            var closing = source.Lines.GetLineFromPosition(element.EndTag.SpanStart);
            if (opening.LineNumber == closing.LineNumber)
            {
                continue;
            }

            var textAfterOpening = source.ToString(TextSpan.FromBounds(
                element.StartTag.Span.End, opening.End));
            var textBeforeClosing = source.ToString(TextSpan.FromBounds(
                closing.Start, element.EndTag.SpanStart));
            if (!string.IsNullOrWhiteSpace(textAfterOpening) || textBeforeClosing.Trim() != "///")
            {
                context.ReportDiagnostic(Diagnostic.Create(_documentationLayout, element.StartTag.GetLocation(), maxLength));
            }
        }
    }

    private const int DEFAULT_LINE_LENGTH = 90;
    private static readonly DiagnosticDescriptor _parameterDocumentation = new(
        "SS0004", "Document the parameter", "Add a non-empty <param> description for '{0}'",
        "Documentation", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor _documentationLayout = new(
        "SS0005", "Align and wrap XML documentation",
        "Align XML documentation with the declaration, use separate lines for multiline tags, and wrap at {0} columns",
        "Documentation", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
