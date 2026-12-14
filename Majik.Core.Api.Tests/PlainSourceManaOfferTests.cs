using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5808 — a priority's offer beside a Signet and fourteen non-basic lands: a
/// cost one mana too dear is refused and one the board makes is offered and
/// cast, within a bound on search states (CR 601.2g). The plain lands are
/// decided once, not as every subset of the tapped ones.
/// </summary>
public sealed class PlainSourceManaOfferTests(ITestOutputHelper output)
{
    /// <summary>The ten original duals and four shocklands.</summary>
    private static readonly string[] FourteenLands =
    [
        "Tundra", "Underground Sea", "Badlands", "Taiga", "Savannah", "Scrubland", "Volcanic Island", "Bayou",
        "Plateau", "Tropical Island", "Hallowed Fountain", "Watery Grave", "Blood Crypt", "Stomping Ground",
    ];

    [Fact]
    public async Task InAGame_ASignetAndFourteenLands_OfferAndPayTheSpell()
    {
        using var game = new TestGame();
        var sources = new[] { "Dimir Signet" }.Concat(FourteenLands)
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToList();
        game.SetTurn(game.Alice);
        var tooDear = InHand(game, new Artifact("Too dear", "{14}{U}{B}"));
        var payable = InHand(game, new Artifact("Payable", "{13}{U}{B}"));

        ManaPaymentResolver.ResetSearchStates();
        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        var states = ManaPaymentResolver.SearchStatesTotal;

        output.WriteLine($"offer: {states} states, {ManaPaymentResolver.OrderedSearchStatesTotal} ordered");
        Assert.Contains(payable.InstanceId, legal.CastableCardIds);
        Assert.DoesNotContain(tooDear.InstanceId, legal.CastableCardIds);
        Assert.InRange(states, 1, 5_000);
        Assert.True(await game.CastAsync(game.Alice, payable));
        Assert.All(sources, source => Assert.True(source.IsTapped));
    }

    private static Card InHand(TestGame game, Card card)
    {
        card.SetController(game.Alice);
        return game.Place(game.Alice, card, ZoneType.Hand);
    }
}
