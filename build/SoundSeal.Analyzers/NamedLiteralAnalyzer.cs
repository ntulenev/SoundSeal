using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoundSeal.Analyzers;

/// <summary>Finds inline numbers, characters and strings used as syntax or format tokens.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NamedLiteralAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(InlineLiteral);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.NumericLiteralExpression,
            SyntaxKind.CharacterLiteralExpression, SyntaxKind.StringLiteralExpression,
            SyntaxKind.Utf8StringLiteralExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var literal = (LiteralExpressionSyntax)context.Node;
        if (!RequiresName(literal) || IsNamed(literal))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(InlineLiteral, literal.GetLocation(), literal.Token.Text));
    }

    private static bool RequiresName(LiteralExpressionSyntax literal)
    {
        if (literal.IsKind(SyntaxKind.NumericLiteralExpression))
        {
            if (literal.Token.Value is decimal decimalValue)
            {
                return decimalValue != 0 && decimalValue != 1;
            }

            var value = Convert.ToDouble(literal.Token.Value, CultureInfo.InvariantCulture);
            return value != 0 && value != 1;
        }

        if (!literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return true;
        }

        var text = literal.Token.ValueText;
        return text.Length > 0 && (text.All(c => char.IsPunctuation(c) || char.IsSymbol(c) || char.IsControl(c))
            || text.StartsWith(@"\", StringComparison.Ordinal)
            || text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || (text.Length == 3 && text[0] == '%' && Uri.IsHexDigit(text[1]) && Uri.IsHexDigit(text[2]))
            || Guid.TryParseExact(text, "D", out _));
    }

    private static bool IsNamed(LiteralExpressionSyntax literal)
    {
        foreach (var ancestor in literal.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                    return false;
                case AttributeSyntax:
                case EnumMemberDeclarationSyntax:
                    return true;
                case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } initializer:
                    return declarator.Parent?.Parent switch
                    {
                        FieldDeclarationSyntax field =>
                            field.Modifiers.Any(SyntaxKind.ConstKeyword) || field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
                        LocalDeclarationStatementSyntax local =>
                            local.Modifiers.Any(SyntaxKind.ConstKeyword) || IsDirectInitializer(initializer.Value, literal),
                        _ => false
                    };
            }
        }

        return false;
    }

    private static bool IsDirectInitializer(ExpressionSyntax value, LiteralExpressionSyntax literal)
    {
        while (true)
        {
            switch (value)
            {
                case ParenthesizedExpressionSyntax parentheses:
                    value = parentheses.Expression;
                    break;
                case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.UnaryMinusExpression)
                    || unary.IsKind(SyntaxKind.UnaryPlusExpression):
                    value = unary.Operand;
                    break;
                default:
                    return value == literal;
            }
        }
    }

    private static readonly DiagnosticDescriptor InlineLiteral = new(
        "SS0002", "Name the literal", "Give '{0}' a name that describes its role",
        "Readability", DiagnosticSeverity.Error, isEnabledByDefault: true);
}
