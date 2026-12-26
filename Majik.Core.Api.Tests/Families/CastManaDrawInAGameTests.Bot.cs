using FluentAssertions;
using Majik.Bot;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastManaDrawInAGameTests
{
    [Fact]
    public async Task ABotUsesDistinctColorsWhenThreeSwampsCouldPay()
    {
        using var game = NewGame();
        foreach (var land in new[] { "Swamp", "Swamp", "Swamp", "Forest", "Island" })
            game.Place(game.Alice, land);
        var card = game.Place(game.Alice, Truths, ZoneType.Hand);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(card);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        ((Spell)game.Services.Stack.Top!).ManaSpent.DistinctColors.Should().HaveCount(3);
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();
        draws.Should().HaveCount(3).And.OnlyContain(draw => draw.Player == game.Alice);
        game.Alice.LifeTotal.Should().Be(17);
    }

    [Theory]
    [InlineData(Truths, 3, 20)]
    [InlineData(Truths, 12, 3)]
    [InlineData(Spectrum, 4, 20)]
    public async Task ABotHoldsTheSpellWhenThePriceCouldTakeItsNextDrawOrLastLife(string name, int library, int life)
    {
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Island", library)], Life: life),
            bob: new(Deck: ScenarioKit.Library));
        foreach (var land in new[] { "Swamp", "Forest", "Island", "Mountain" })
            game.Place(game.Alice, land);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        action.Should().NotBeOfType<PriorityAction.CastSpell>();
        card.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A cast from exile for the mana cost is an alternative cost that still takes three mana, so it can cost three
    /// life (CR 118.9, 601.2f). Both bots hold it at three life and cast it with life to spare.</summary>
    [Theory]
    [InlineData(false, 3, ZoneType.Exile, 3)]
    [InlineData(false, 20, ZoneType.Graveyard, 17)]
    [InlineData(true, 3, ZoneType.Exile, 3)]
    [InlineData(true, 20, ZoneType.Graveyard, 17)]
    public async Task ABotCountsTheColorsOfAnAlternativeCost(bool clientBot, int life, ZoneType end, int left)
    {
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Island", 12)], Life: life),
            bob: new(Deck: ScenarioKit.Library));
        foreach (var land in new[] { "Swamp", "Forest", "Island" }) game.Place(game.Alice, land);
        var card = game.Place(game.Alice, Truths, ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.ItsManaCost);
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        card.Zone.Should().Be(end);
        game.Alice.LifeTotal.Should().Be(left);
        game.Alice.HasLost.Should().BeFalse();
    }
}
