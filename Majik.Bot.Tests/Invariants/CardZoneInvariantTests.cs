using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// CR 400.1 — the card-conservation invariant counts an object that stands for
/// a card as that card: a back face of a double-faced card (CR 712.8a) and a
/// face-down permanent over a card that is not a creature card (CR 701.40a).
/// Each game is played; a finding here is the checker's fault.
/// </summary>
public class CardZoneInvariantTests
{
    private static Dictionary<Guid, (string Name, Player Owner)> Cards(TestGame game) =>
        new[] { game.Alice, game.Bob }
            .SelectMany(p => InvariantContext.Zones.SelectMany(z => p.Zones.GetZone(z).GetCards(), (_, c) => (p, c)))
            .ToDictionary(x => x.c.InstanceId, x => (x.c.Name, x.p));

    private static IEnumerable<Finding> Check(TestGame game, Dictionary<Guid, (string Name, Player Owner)> start) =>
        new CardZoneInvariant().Check(new InvariantContext
        {
            Services = game.Services,
            Players = [game.Alice, game.Bob],
            StartingCards = start,
            Step = StepStateType.PreCombatMain,
            Turn = 1,
        });

    [Fact]
    public async Task AModalDoubleFacedCardPlayedAsItsLand_IsTheCardItStandsFor()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Sea Gate Restoration", ZoneType.Hand);
        var start = Cards(game);
        game.Script(game.Alice).QueueYesNo(false); // do not pay 3 life

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], MdfcBackFace: true))).Should().BeTrue();

        game.Alice.Zones.Battlefield.GetCards().Single().Name.Should().Be("Sea Gate, Reborn");
        Check(game, start).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Forest")]                // a land card
    [InlineData("Razorgrass Ambush")]     // a modal double-faced card, an instant on its front
    public async Task AManifestedCardThatIsNotACreatureCard_IsTheCardItStandsFor(string manifested)
    {
        using var game = new TestGame();
        var card = game.Place(game.Bob, manifested, ZoneType.Library);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var shift = game.Place(game.Alice, "Reality Shift", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{U}");
        var start = Cards(game);

        (await game.CastAsync(game.Alice, shift, bears)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.Zones.Battlefield.GetCards().Should().ContainSingle()
            .Which.Should().BeOfType<ManifestedCreature>().Which.UnderlyingCard.Should().BeSameAs(card);
        Check(game, start).Should().BeEmpty();
    }
}
