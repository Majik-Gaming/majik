using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// The comparison of a card's two builds (<c>replace-factories</c>): fixtures that must be told apart and a pair that
/// must not, and, when <c>MAJIK_COMPARE_CARDS</c> names a file of card names, the cohort itself, its differences
/// written to <c>MAJIK_COMPARE_OUT</c>.
/// </summary>
public sealed class RouteComparisonTests
{
    private const string Creature = "Grizzled Outrider";

    private static CardDefinition As(int power, params string[] keywords)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Creature)!;
        var builder = CardDefinition.Creature(row.Name, row.ManaCost!, power, 5)
            .WithSubtypes(Majik.Core.Cards.Types.CardSubtype.Elf, Majik.Core.Cards.Types.CardSubtype.Warrior);
        foreach (var keyword in keywords) builder.WithKeyword(keyword);
        return builder.Build();
    }

    [Fact]
    public async Task ADefinitionThatPlaysAlike_HasNoDifference()
    {
        var generated = DefinitionGenerator.GenerateReplacing(
            EmbeddedCardRepository.Shared.GetByName(Creature)!, typeof(RouteComparisonTests)).Card!;

        (await RouteComparison.CompareAsync(Creature, null, generated.Definition)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(6)]
    [InlineData(5, "Flying")]
    public async Task ADefinitionWithAnotherPowerOrAnotherAbility_IsReported(int power, params string[] keywords)
    {
        (await RouteComparison.CompareAsync(Creature, null, As(power, keywords))).Should().NotBeEmpty();
    }

    [Fact]
    public async Task TheCohortNamedByTheEnvironment_PlaysAlikeOnBothRoutes()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMPARE_CARDS") is not { Length: > 0 } cards) return;

        var differences = new List<string>();
        var played = new List<string>();
        var compared = 0;
        foreach (var card in File.ReadAllLines(cards).Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var row = EmbeddedCardRepository.Shared.GetByName(card)!;
            var result = DefinitionGenerator.GenerateReplacing(row, typeof(RouteComparisonTests));
            if (result.Card is not { } generated) differences.Add($"{card}: not generated: {string.Join("; ", result.Refusals)}");
            else differences.AddRange(await RouteComparison.CompareAsync(card, null, generated.Definition, played));
            compared++;
        }

        if (Environment.GetEnvironmentVariable("MAJIK_COMPARE_OUT") is { Length: > 0 } report)
            File.WriteAllText(report, $"compared {compared}\n{string.Join("\n", played)}\n\n{string.Join("\n\n", differences)}\n");
        else differences.Should().BeEmpty();
    }
}
