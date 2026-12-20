using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5665 step 2 — the expend lines of the pool (CR 700.14) as cards: each card the triggered line family claims an expend line
/// of is built from its definition with the abilities it prints and no other. A game test plays the ability under proof, so an
/// ability the card does not print, written beside the right one, would pass them all.
/// </summary>
[Trait("Category", "Guard")]
public sealed class ExpendLinesInAGameTests
{
    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);

    private static IEnumerable<string> ExpendCards() => Family.All()
        .Where(claim => claim.Reading.Parameters.StartsWith(TriggeredLineFamily.Expend + ";", StringComparison.Ordinal)
            || claim.Reading.Parameters.StartsWith(TriggeredLineFamily.ExpendOpponentDamage + ";", StringComparison.Ordinal))
        .Select(claim => claim.Card).Distinct().Order(StringComparer.Ordinal);

    /// <summary>What a card's built abilities have that the printed card has not: every ability beyond one for each printed
    /// line (a line of one keyword is one ability), in the order the lines print.</summary>
    internal static IReadOnlyList<AbilityDef> Unprinted(IReadOnlyList<AbilityDef> abilities, int printedLines) =>
        [.. abilities.Skip(printedLines)];

    private static int PrintedLines(string name) =>
        Majik.Core.CardText.PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Count(line => line.Number > 0);

    [Fact]
    public void TheCardsOfThePool_AreFoundAndHaveDefinitions()
    {
        ExpendCards().Should().Contain(["Bakersbane Duo", "Bark-Knuckle Boxer", "Brambleguard Veteran", "Junkblade Bruiser", "Roughshod Duo",
            "Wandertale Mentor", "Teapot Slinger"], "each of them has every line proved");
    }

    [Fact]
    public void EveryCardWithADefinition_HasTheAbilitiesItPrintsAndNoOther()
    {
        var checkedCards = 0;
        foreach (var name in ExpendCards())
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is not { } definition) continue;
            checkedCards++;
            var face = definition.Faces.Single();
            face.Abilities.Count.Should().Be(PrintedLines(name), $"{name} is built with one ability for each printed line");
            Unprinted(face.Abilities, PrintedLines(name)).Should().BeEmpty(name);
            face.Abilities.OfType<TriggeredAbilityDef>().Count(a => a.When is TriggerDef.Expend).Should().Be(1, name);
        }

        checkedCards.Should().BeGreaterThanOrEqualTo(5);
    }

    // The proof must reject a card with an ability it does not print: a keyword, a second trigger, a mana ability.
    [Fact]
    public void ACardWithAnAbilityItDoesNotPrint_IsRejected()
    {
        var definition = NamedCardFactory.DeclaredDefinitionOf("Wandertale Mentor")!;
        var face = definition.Faces.Single();
        var printed = PrintedLines("Wandertale Mentor");
        Unprinted(face.Abilities, printed).Should().BeEmpty();

        AbilityDef[] extras =
        [
            new AbilityDef.Keyword("Lifelink"),
            face.Abilities.OfType<TriggeredAbilityDef>().Single(),
            new TapManaDef(Seq.Of("{R}")),
        ];
        foreach (var extra in extras)
        {
            AbilityDef[] built = [.. face.Abilities, extra];
            Unprinted(built, printed).Should().ContainSingle().Which.Should().Be(extra);
        }
    }
}
