using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// First-class no-mana-cost shell (CR 118.6 / 202.1a / 601.2a).
///
/// A card with no mana cost has mana value zero. A definition card with no
/// mana cost relies on CR 118.6 to refuse an ordinary cast. The legacy shells
/// covered here also carry their own restriction against casting from hand.
/// </summary>
public class NoManaCostShellTests
{
    private readonly Player _alice = new("Alice", 20);

    public static IEnumerable<object[]> EmptyCostCards()
    {
        yield return new object[] { "Ancestral Vision" };
        yield return new object[] { "Crashing Footfalls" };
        yield return new object[] { "Glimpse of Tomorrow" };
        yield return new object[] { "Living End" };
        yield return new object[] { "Mox Tantalite" };
        yield return new object[] { "Sol Talisman" };
    }

    [Theory]
    [MemberData(nameof(EmptyCostCards))]
    public void PrintedCost_IsGenuinelyEmpty_ManaValueZero(string name)
    {
        var card = NamedCardFactory.Create(name, _alice);

        // CR 202.1a — a card with no mana cost has an empty mana cost...
        card.ManaCost.Should().BeEmpty(
            $"{name} has no printed mana cost (Scryfall mana_cost == \"\").");

        // CR 202.3 — ...and therefore mana value 0, matching the seed row.
        var concrete = card.Should().BeAssignableTo<Card>().Subject;
        concrete.ManaCostValue.TotalValue.Should().Be(0,
            $"a card with no printed mana cost has mana value 0 (CR 202.3).");
    }

    [Theory]
    [MemberData(nameof(EmptyCostCards))]
    public async Task CannotBeCastFromHand_OnlyViaAltCast(string name)
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        if (name is "Glimpse of Tomorrow" or "Living End")
        {
            card.RestrictedCastZones.Should().Contain(ZoneType.Hand, "the legacy shell has its own zone restriction");
            return;
        }

        card.Definition.Should().NotBeNull();
        await Refused();
        game.AddMana(game.Alice, "{W}{U}{B}{R}{G}{C}");
        game.Alice.ManaPool.Total.Should().Be(6);
        await Refused();

        async Task Refused()
        {
            using var scope = game.Game.EnterScope();
            new OfferDryRun(game.Context(), game.Services.Effects).WhyNotCast(card, alternative: null, additional: null)
                .Should().Contain("it has no mana cost (CR 118.6)");
            (await game.CastAsync(game.Alice, card)).Should().BeFalse();
            card.Zone.Should().Be(ZoneType.Hand);
        }
    }
}
