using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Tests.CardText;
using Majik.Core.ValueObjects;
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

    [Fact]
    public void GeneratedDefinitionsDoNotSubstituteFixedProtectionForAChoice()
    {
        var entries = GeneratedCardInventory.Entries;
        entries.Should().NotBeEmpty();
        var problems = entries.SelectMany(entry =>
            EmbeddedCardRepository.Shared.GetByName(entry.Name) is { } row && ChosenLine.IsMatch(row.OracleText ?? "")
                ? FixedProtection(row, entry.Declaration).Select(quality => $"{entry.Name}: {quality}")
                : []);
        problems.Should().BeEmpty("a chosen protection is asked on resolution (CR 608.2d)");
    }

    [Fact]
    public void DecodedProtectionFromAFixedColorDoesNotSatisfyThePrintedChoice()
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Chosen Protection",
            OracleText = "Protection from black\nWhen this creature enters, it gains protection from the color of your choice until end of turn.",
        };
        var key = DefinitionGenerator.ClassName(row.Name);
        var authored = CardDefinition.Creature(row.Name, "{W}", 1, 1)
            .WithAbility(new ColorProtectionDef(ManaColor.Black))
            .WithAbility(new ColorProtectionDef(ManaColor.White))
            .Build();
        var decoded = DefinitionText.Read(DefinitionText.Write(key, authored), key, row.Name);

        FixedProtection(row, decoded).Should().Equal("White");
    }

    private static IEnumerable<string> FixedProtection(CardEntity row, CardDefinition definition)
    {
        var lines = (row.OracleText ?? "").Split('\n');
        if (!lines.Any(ChosenLine.IsMatch)) yield break;

        var fixedLines = lines.Where(line => !ChosenLine.IsMatch(line)
            && line.Contains("protection from ", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var ability in StoredDefinitionRecords.OfType<AbilityDef>(definition))
        {
            var quality = ability switch
            {
                ColorProtectionDef protection => protection.Color.ToString(),
                ProtectionGrantDef protection => protection.Text,
                AbilityDef.Keyword { Name: var name } when name.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase) =>
                    name["Protection from ".Length..],
                AbilityDef.Keyword { Name: var name } when name.Equals("Protection", StringComparison.OrdinalIgnoreCase) => "",
                _ => null,
            };
            if (quality == "" || quality is not null && !fixedLines.Any(line =>
                    Regex.IsMatch(line, $@"\bfrom {Regex.Escape(quality)}\b", RegexOptions.IgnoreCase)))
                yield return quality.Length == 0 ? "bare protection keyword" : quality;
        }
    }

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
