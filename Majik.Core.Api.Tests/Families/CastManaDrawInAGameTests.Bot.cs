using FluentAssertions;
using Majik.Bot;
using Majik.Core.Events;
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
}
