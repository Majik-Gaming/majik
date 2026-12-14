using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// #5835 — CR 118.6: a permission to play a card with no mana cost gives no
/// way to cast it. A bot that may play such a card from exile casts what it
/// can and leaves it where it is.
/// </summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndCardsWithNoManaCostTests
{
    private static (Card Vision, Card Bears) Arrange(TestGame game)
    {
        var alice = game.Alice;
        for (var i = 0; i < 4; i++) game.Place(alice, i % 2 == 0 ? "Forest" : "Island");
        var vision = game.Place(alice, "Ancestral Vision", ZoneType.Exile);
        var bears = game.Place(alice, "Grizzly Bears", ZoneType.Exile);
        foreach (var card in new[] { vision, bears })
        {
            ExilePlayPermission.Grant(card, alice, ExileCastPrice.ItsManaCost);
        }

        return (vision, bears);
    }

    [Fact]
    public async Task TheHeuristicBotAgent_CastsWhatItCan_AndNeverProposesTheCardWithNoManaCost()
    {
        using var game = new TestGame();
        var (vision, bears) = Arrange(game);
        game.SetTurn(game.Alice);
        var bot = new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());

        var first = (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().BeOfType<PriorityAction.CastSpell>().Subject;
        first.Card.Should().BeSameAs(bears);
        (await game.ActAsync(game.Alice, first)).Should().BeTrue();
        await game.ResolveAsync();

        var next = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        next.Should().NotBeOfType<PriorityAction.CastSpell>("CR 118.6");
        vision.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("frozen-fb1")]
    public async Task ABotGame_WithSuchACardInExile_GoesOn(string strategy)
    {
        using var game = new TestGame(
            alice: new(Deck: ["Island", "Island", "Island", "Island", "Island", "Island"]),
            bob: new(Deck: ["Island", "Island", "Island", "Island", "Island", "Island"]));
        var (vision, bears) = Arrange(game);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, strategy));

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5);

        result.Should().NotBeNull();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        vision.Zone.Should().Be(ZoneType.Exile);
    }
}
