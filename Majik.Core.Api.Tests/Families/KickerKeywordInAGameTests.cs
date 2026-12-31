using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.33a: "Kicker {cost}" offers the cast a second way, which costs the kicker more and marks the spell
/// kicked. Verix Bladewing's two lines are played by <see cref="VerixBladewingInAGameTests"/>.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(KickerKeywordFamily.FamilyName)]
public sealed class KickerKeywordInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = new CardLineGame(async (card, lines) =>
    {
        var spell = EmbeddedCardRepository.Shared.GetByName(card)!.TypeLine is var type
            && (type.Contains("Instant", StringComparison.Ordinal) || type.Contains("Sorcery", StringComparison.Ordinal));
        foreach (var line in lines)
            foreach (var seats in new[] { 2, 4 })
                // An instant or sorcery needs targets for both ways of casting it, which the games of its kicked
                // paragraph hold: they pay the printed cost and the kicker.
                if (spell) await SpellRowGame.For("kicked").PlayCard(card, NodePilot.Variant.Plain, seats);
                else if (ManaCostFamily.IsFixedCost(line.Parameters)) await CastBothWays(card, line.Parameters, seats);
                else await CastPrintedWays(card, seats);
    });

    // The game of one card, which the sweep over replaced factories asks for.
    internal static Task Plays(string card, NodePilot.Variant _) =>
        LineGame.Play(card, FamilyRegistry.LineFamily(KickerKeywordFamily.FamilyName).LinesOf(card));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task TheKickerIsAnExtraCostOfTheCast(int seats) => CastBothWays("Verix Bladewing", "{3}", seats);

    private static async Task CastPrintedWays(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var sample = Table.New(atLeast: seats);
        var printed = Assert.IsAssignableFrom<Card>(sample.Place(sample.Alice, name, ZoneType.Hand)).PrintedKickers;
        var choices = printed switch
        {
            [{ Repeatable: true }] => new KickerChoices[] { default, new(1), new(2) },
            [_] => [default, new(1)],
            [_, _] => [default, new(1), new(0, 1), new(1, 1)],
            _ => throw new InvalidOperationException($"{name} must have a printed kicker."),
        };
        foreach (var paid in choices)
        {
            using var game = Table.New(atLeast: seats);
            var card = Assert.IsAssignableFrom<Card>(game.Place(game.Alice, name, ZoneType.Hand));
            await LinkedKickerInAGameTests.PayPrintedKickers(game, card, paid);
        }
    }

    private static async Task CastBothWays(string name, string kickerText, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        foreach (var kicked in new[] { false, true })
        {
            using var game = Table.New(atLeast: seats);
            var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
            var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
            kicker.KickerCost.ToBraceString().Should().Be(kickerText, name);
            KickerAbilityDetector.HasKickerAbility(card).Should().BeTrue(name);
            if (CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura))
            {
                var host = game.Place(game.Bob, "Grizzly Bears");
                game.Script(game.Alice).OtherTargets = _ => [host];
            }
            game.AddMana(game.Alice, card.ManaCost);
            if (kicked)
            {
                Assert.False(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])),
                    $"{name}: the printed cost does not pay the kicker");
                game.AddMana(game.Alice, kickerText);
            }

            IAdditionalCost[] costs = kicked ? [kicker] : [];
            Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: costs)));
            game.Alice.ManaPool.IsEmpty.Should().BeTrue(name);
            Assert.IsType<SpellOnStack>(game.Services.Stack.Top).WasKicked.Should().Be(kicked, name);
        }
    }
}
