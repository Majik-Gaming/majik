using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Majik.Codemod.Rewrites;

/// <summary>Reads presence under CR 702.26b while retaining the zone tag under CR 702.26d.</summary>
public sealed class PresentOnBattlefield : Rewrite
{
    private const string Cards = "Majik.Core.Cards";
    private const string Zones = "Majik.Core.Zones";
    private const string Presence = "IsPresentOnBattlefield";
    internal const string Unknown = "not understood: ";

    public override string Name => "present-on-battlefield";
    public override string Description => "Read live battlefield presence without changing retained zone questions";
    public override bool MayApplyTo(string text) => text.Contains("Battlefield", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var name in file.Root.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (name.Identifier.ValueText != "Battlefield") continue;
            ExpressionSyntax battlefield = name.Parent is MemberAccessExpressionSyntax member && member.Name == name
                ? member : name;
            if (name.Parent is QualifiedNameSyntax qualified && qualified.Right == name)
                battlefield = qualified;
            var binding = file.Model.GetSymbolInfo(battlefield);
            var bound = binding.Symbol ?? (binding.CandidateSymbols is [var candidate] ? candidate : null);
            if (bound is not IFieldSymbol field
                || !Roslyn.IsType(field.ContainingType, Zones, "ZoneType"))
                continue;

            while (battlefield.Parent is ParenthesizedExpressionSyntax grouping)
                battlefield = grouping;
            if (battlefield.Parent is TypePatternSyntax typePattern)
                VisitPattern(file, typePattern);
            else if (battlefield.Parent is ConstantPatternSyntax constant)
                VisitPattern(file, constant);
            else if (battlefield.Parent is BinaryExpressionSyntax binary
                && (binary.IsKind(SyntaxKind.EqualsExpression) || binary.IsKind(SyntaxKind.NotEqualsExpression) || binary.IsKind(SyntaxKind.IsExpression)))
                VisitComparison(file, binary, binary.Left == battlefield ? binary.Right : binary.Left, !binary.IsKind(SyntaxKind.NotEqualsExpression));
            else if (battlefield.Parent is CaseSwitchLabelSyntax label
                && label.FirstAncestorOrSelf<SwitchStatementSyntax>() is { } statement)
                ReportZoneTest(file, label, statement.Expression);
        }
    }

    private static void VisitComparison(FileContext file, BinaryExpressionSyntax site, ExpressionSyntax zone, bool positive)
    {
        zone = Unwrap(zone);
        var (symbol, property, conditional) = Read(file, zone);
        if (!CanMove(file, site, zone, symbol, property)) return;

        if (HasInteriorComment(site))
        {
            file.Skipped(site, "comment in the comparison explains a site to review by hand");
            return;
        }

        var read = Rename(zone, property!, Presence);
        if (conditional) read += positive ? " == true" : " != true";
        else if (!positive) read = "!" + read;
        file.Rewritten(site, "live card presence", FileContext.Replace(site, read));
    }

    private static void VisitPattern(FileContext file, PatternSyntax constant)
    {
        PatternSyntax pattern = constant;
        while (pattern.Parent is ParenthesizedPatternSyntax or UnaryPatternSyntax or BinaryPatternSyntax)
            pattern = (PatternSyntax)pattern.Parent;
        var positive = true;
        var inner = pattern;
        while (inner is ParenthesizedPatternSyntax or UnaryPatternSyntax)
        {
            if (inner is ParenthesizedPatternSyntax grouping)
                inner = grouping.Pattern;
            else if (inner is UnaryPatternSyntax negation)
            {
                positive = !positive;
                inner = negation.Pattern;
            }
        }
        var mixed = inner != constant;
        switch (pattern.Parent)
        {
            case SubpatternSyntax subpattern:
                var propertyOperation = (file.Model.GetOperation(subpattern) as IPropertySubpatternOperation)?.Member;
                var symbol = (propertyOperation as IPropertyReferenceOperation)?.Property;
                var property = subpattern.ExpressionColon?.Expression switch
                {
                    IdentifierNameSyntax id => id,
                    MemberAccessExpressionSyntax access => access.Name as IdentifierNameSyntax,
                    _ => null,
                };
                symbol ??= property is null ? null : file.Model.GetSymbolInfo(property).Symbol as IPropertySymbol;
                if (!CanMove(file, subpattern, subpattern.ExpressionColon?.Expression, symbol, property)) break;
                if (mixed)
                    file.Skipped(subpattern, "mixed zone pattern needs the other zone branches reviewed by hand");
                else if (HasInteriorComment(pattern))
                    file.Skipped(subpattern, "comment in the comparison explains a site to review by hand");
                else
                    file.Rewritten(subpattern, "live card presence", FileContext.Replace(property!, Presence),
                        FileContext.Replace(pattern, positive ? "true" : "false"));
                break;
            case IsPatternExpressionSyntax test when !mixed:
                var zone = Unwrap(test.Expression);
                var (member, terminal, conditional) = Read(file, zone);
                if (!CanMove(file, test, zone, member, terminal)) break;
                if (HasInteriorComment(test))
                {
                    file.Skipped(test, "comment in the comparison explains a site to review by hand");
                    break;
                }
                var read = Rename(zone, terminal!, Presence);
                read = conditional ? read + (positive ? " is true" : " is not true") : positive ? read : "!" + read;
                file.Rewritten(test, "live card presence", FileContext.Replace(test, read));
                break;
            case IsPatternExpressionSyntax test:
                ReportZoneTest(file, test, test.Expression);
                break;
            case SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax choose }:
                ReportZoneTest(file, pattern, choose.GoverningExpression);
                break;
            case CasePatternSwitchLabelSyntax label
                when label.FirstAncestorOrSelf<SwitchStatementSyntax>() is { } statement:
                ReportZoneTest(file, label, statement.Expression);
                break;
        }
    }

    private static void ReportZoneTest(FileContext file, SyntaxNode site, ExpressionSyntax expression)
    {
        var zone = Unwrap(expression);
        var (symbol, property, _) = Read(file, zone);
        if (CanMove(file, site, zone, symbol, property))
            file.Skipped(site, "mixed zone pattern or switch needs the other zone branches reviewed by hand");
    }

    private static (ISymbol? Symbol, SimpleNameSyntax? Terminal, bool Conditional) Read(FileContext file, ExpressionSyntax expression)
    {
        var read = expression;
        while (read is ConditionalAccessExpressionSyntax conditional)
            read = conditional.WhenNotNull;
        var terminal = read switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SimpleNameSyntax name => name,
            _ => null,
        };
        return (file.Model.GetSymbolInfo(read).Symbol, terminal, expression is ConditionalAccessExpressionSyntax);
    }

    private static bool CanMove(FileContext file, SyntaxNode site, ExpressionSyntax? expression, ISymbol? symbol, SimpleNameSyntax? terminal)
    {
        string? reason;
        if (symbol is IPropertySymbol p && p.Name == "Zone" && IsCard(p.ContainingType))
            reason = RetainedZoneQuestions.Reason(file, site, expression);
        else if (symbol is ILocalSymbol local && IsZone(local.Type) && SavedCardZone(file, local))
            reason = Unknown + "zone captured through a local";
        else if (symbol is null && terminal?.Identifier.ValueText == "Zone")
            reason = Unknown + "cannot bind Zone";
        else if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression })
            reason = "coalesced zone can be a recorded or last known zone";
        else if (symbol is IPropertySymbol property && (IsZone(property.Type) || IsZonePropertyName(property.Name)))
            reason = NonCardReason(property);
        else if ((symbol is ILocalSymbol l && IsZone(l.Type)) || (symbol is IParameterSymbol parameter && IsZone(parameter.Type))
            || (symbol is IFieldSymbol field && IsZone(field.Type)))
            reason = "zone value carried separately from a live card";
        else
            return false;

        if (reason is null) return true;
        file.Skipped(site, reason);
        return false;
    }

    private static string NonCardReason(IPropertySymbol property)
    {
        var type = property.ContainingType;
        if (type.Name is "ObjectSnapshot" or "IObjectView" or "SeatCardView" or "CardMemoryEntry")
            return "snapshot or object view records the zone";
        if (type.Name == "ZoneSelector" || type.ContainingNamespace.ToDisplayString().StartsWith("Majik.Core.CardText", StringComparison.Ordinal))
            return "target specification or printed definition names a zone";
        if (property.Name is "From" or "To" or "FromZone" or "ToZone" or "OldZone" or "NewZone" || type.Name.EndsWith("Event", StringComparison.Ordinal))
            return "move or event records the zone";
        if (type.Name == "BoardObject")
            return "layer projection already has a filtered object list";
        if (type.Name is "Zone" or "IZone")
            return "zone container identity";
        return $"zone tag of {type.Name}.{property.Name}";
    }

    private static bool SavedCardZone(FileContext file, ILocalSymbol local) =>
        local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value }
        && Read(file, Unwrap(value)).Symbol is IPropertySymbol { Name: "Zone" } property
        && IsCard(property.ContainingType);

    private static bool IsZone(ITypeSymbol type) => Roslyn.IsType(type, Zones, "ZoneType")
        || type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var value] }
            && Roslyn.IsType(value, Zones, "ZoneType");

    private static bool IsZonePropertyName(string name) =>
        name is "Zone" or "FromZone" or "ToZone" or "OldZone" or "NewZone" or "FunctionsIn";

    private static bool IsCard(INamedTypeSymbol type) =>
        Roslyn.IsType(type, Cards, "Card") || Roslyn.IsType(type, Cards, "Permanent") || Roslyn.IsType(type, Cards, "ICard");

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parentheses) expression = parentheses.Expression;
        return expression;
    }

    private static string Rename(ExpressionSyntax zone, SimpleNameSyntax terminal, string replacement) =>
        zone.ToString().Remove(terminal.SpanStart - zone.SpanStart, terminal.Span.Length)
            .Insert(terminal.SpanStart - zone.SpanStart, replacement);

    private static bool HasInteriorComment(SyntaxNode node) =>
        node.DescendantTrivia(node.Span).Any(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) || trivia.IsDirective);
}
