using Majik.Bot;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SacrificeReturnFromGraveyardInAGameTests
{
    [Theory]
    [InlineData(2, false, 0)]
    [InlineData(2, false, 3)]
    [InlineData(2, true, 0)]
    [InlineData(2, true, 3)]
    [InlineData(4, false, 0)]
    [InlineData(4, false, 1)]
    [InlineData(4, false, 3)]
    [InlineData(4, true, 0)]
    [InlineData(4, true, 1)]
    [InlineData(4, true, 3)]
    public async Task BothBotsCastOnlyForAWorthwhileReturn(int seats, bool clientBot, int returnsAvailable)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, Promise, ZoneType.Hand);
        var cheap = Warrior(game, game.Alice, ZoneType.Battlefield, size: 1);
        var valuable = Creature(game, game.Alice, "Valuable Warrior", ZoneType.Battlefield, CardSubtype.Warrior);
        var returns = Enumerable.Range(0, returnsAvailable)
            .Select(_ => Warrior(game, game.Alice, ZoneType.Graveyard)).ToArray();
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Swamp");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Empty(sacrifices);
        if (returnsAvailable < 3)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            if (returnsAvailable == 1)
            {
                Assert.True(await game.CastAsync(game.Alice, spell));
                await game.ResolveAsync();
                Assert.Empty(sacrifices);
                Assert.Equal(ZoneType.Graveyard, returns[0].Zone);
            }
            return;
        }

        var cast = Assert.IsType<PriorityAction.CastSpell>(action);
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Same(cheap, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(ZoneType.Graveyard, cheap.Zone);
        Assert.Equal(ZoneType.Battlefield, valuable.Zone);
        Assert.All(returns, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
    }
}
