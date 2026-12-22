using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Rules;

[Trait("Category", "Guard")]
public sealed class ChosenProtectionGuardTests
{
    private const string CardData = "Majik.Core/CardData";
    private static readonly Regex ChosenLine = new(
        @"protection from [^\r\n]*(?:of (?:your|their|its) choice|chosen colou?r)|choose (?:a|one) colou?r[^\r\n]*protection",
        RegexOptions.IgnoreCase);
    private static readonly Regex FixedQuality = new(
        @"^(?:""(?:white|blue|black|red|green|colorless|artifacts)""|(?:\w+\.)*(?:DefaultProtectionColou?r|Quality(?:White|Blue|Black|Red|Green|Colorless|Artifacts)))$",
        RegexOptions.IgnoreCase);

    [Fact]
    public void ChosenProtectionHasNoDefaultOrCastMode() =>
        Offenders(Ratchet.Working).Should().BeEmpty(
            "a chosen protection is asked as the instruction resolves, through ChosenProtection (CR 608.2d)");

    [Theory]
    [InlineData("Resolve(target, ColorlessPicker);")]
    [InlineData("Resolve(target, DefaultPicker);")]
    [InlineData("colorPicker ??= (_, _) => QualityWhite;")]
    [InlineData("var color = colorPicker?.Invoke() ?? QualityWhite;")]
    [InlineData("var grant = GrantedAbility.Protection(\"white\");")]
    [InlineData("var grant = new GrantKeywordUntilEndOfTurnEffect(target, \"protection\");")]
    [InlineData("var grant = GrantedAbility.Protection(QualityForMode(p.ModeIndex));")]
    public void FindsOffendingSitesButAllowsASelectedQuality(string statement)
    {
        var body = CSharpSyntaxTree.ParseText(
            "class Factory { void Resolve() { " + statement + " var lawful = GrantedAbility.Protection(chosen); } }")
            .GetRoot();
        body.DescendantNodes().Where(n => Offense(n, chosenPath: true, clauseComposition: false) is not null)
            .Should().ContainSingle();
        body.DescendantNodes().Where(n => Offense(n, chosenPath: false, clauseComposition: false) is not null)
            .Should().HaveCount(statement.Contains("\"protection\"", StringComparison.Ordinal) ? 1 : 0);
    }

    private static IEnumerable<string> Offenders(Ratchet.ITree tree)
    {
        foreach (var path in tree.FilesContaining(CardData, ".cs", "rotection"))
        {
            var clauseComposition = path.EndsWith("/ClauseCompositionTemplate.cs", StringComparison.Ordinal);
            var code = tree.Read(path)!;
            var root = CSharpSyntaxTree.ParseText(code).GetRoot();
            var chosenFactory = root.DescendantNodes().OfType<AttributeSyntax>().Any(a =>
                a.Name.ToString() == "CardName" &&
                a.ArgumentList?.Arguments is [{ Expression: LiteralExpressionSyntax name }] &&
                PrintsAChosenProtection(name.Token.ValueText));

            var sites = root.DescendantNodes().Select(node =>
            {
                var chosenBinderBranch = node.Ancestors().OfType<IfStatementSyntax>().Any(branch =>
                    branch.Condition.ToString().Contains("GainsProtection", StringComparison.Ordinal));
                var offense = Offense(node, chosenFactory || chosenBinderBranch ||
                    path.EndsWith("/OracleActivatedAbilityBinder.cs", StringComparison.Ordinal), clauseComposition);
                if (offense is null) return null;
                var member = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
                var signature = member is null ? "<field>" :
                    $"{member.Identifier.ValueText}({string.Join(", ", member.ParameterList.Parameters.Select(p => p.Type))})";
                return $"{path}:{signature}: {offense}";
            });

            foreach (var site in sites.OfType<string>().GroupBy(site => site))
                for (var occurrence = 1; occurrence <= site.Count(); occurrence++)
                    yield return $"{site.Key} ({occurrence})";
        }
    }

    private static bool PrintsAChosenProtection(string card) =>
        EmbeddedCardRepository.Shared.GetByName(card) is { } row && ChosenLine.IsMatch(row.OracleText ?? "");

    private static string? Offense(SyntaxNode node, bool chosenPath, bool clauseComposition)
    {
        if (node is LiteralExpressionSyntax literal && literal.Token.ValueText == "protection" &&
            (clauseComposition || literal.Ancestors().Any(n =>
                n is ObjectCreationExpressionSyntax create && create.Type.ToString().Contains("GrantKeyword", StringComparison.Ordinal) ||
                n is InvocationExpressionSyntax invoke && invoke.Expression.ToString().Contains("GrantKeyword", StringComparison.Ordinal))))
            return "bare protection keyword";

        if (!chosenPath) return null;
        if (node is AssignmentExpressionSyntax assignment && assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression)
            && assignment.Left.ToString().EndsWith("Picker", StringComparison.OrdinalIgnoreCase))
            return $"default {assignment.Left} = {assignment.Right.WithoutTrivia()}";

        if (node is BinaryExpressionSyntax coalesce && coalesce.IsKind(SyntaxKind.CoalesceExpression)
            && coalesce.Left.ToString().Contains("Picker", StringComparison.OrdinalIgnoreCase))
            return $"default {coalesce.Left.WithoutTrivia()} ?? {coalesce.Right.WithoutTrivia()}";

        var (name, arguments) = node switch
        {
            InvocationExpressionSyntax call => (call.Expression.ToString().Split('.').Last(), call.ArgumentList.Arguments),
            ObjectCreationExpressionSyntax create => (create.Type.ToString().Split('.').Last(), create.ArgumentList?.Arguments ?? default),
            _ => ("", default),
        };

        if (name is "Protection" or "ProtectionAbility")
        {
            var quality = arguments.FirstOrDefault()?.Expression;
            if (quality is not null && FixedQuality.IsMatch(quality.WithoutTrivia().ToString()))
                return $"fixed grant {quality.WithoutTrivia()}";
        }
        if (name == "Resolve" && arguments.Select(a => a.Expression.WithoutTrivia().ToString())
                .FirstOrDefault(arg => arg.EndsWith("Picker", StringComparison.Ordinal) && char.IsUpper(arg[0])) is { } picker)
            return $"fixed picker {picker}";
        if (name == "QualityForMode" && arguments.Count == 1)
            return $"cast mode {arguments[0].Expression.WithoutTrivia()}";
        return null;
    }
}
