using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GainControlBotsInAGameTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task TheBotWeighsItsOtherPermanentsBeforeCastingAMandatoryGift(bool client, bool ahead)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        if (ahead)
        {
            for (var i = 0; i < 6; i++) Put(game, game.Alice, "Island");
            Put(game, game.Alice, "Craw Wurm");
            Put(game, game.Alice, "Craw Wurm");
        }
        Put(game, game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Sky Swallower", ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "3UU");
        var bot = SeatBot(game, client);
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (ahead) Assert.IsType<PriorityAction.PassAction>(action);
        else Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotActivatesTheTraderToGiveTheRightPermanentToTheRightSeat(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var trader = Put(game, game.Alice, "Bazaar Trader");
        var good = Put(game, game.Alice, "Craw Wurm");
        var recipient = game.Players[^1];
        game.SetTurn(game.Alice, turn: 2);
        var bot = SeatBot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var upkeep = Put(game, game.Alice, "Benthic Djinn");
        recipient.SetLifeTotal(2);
        await Activate(game, bot, trader);

        Assert.Same(game.Alice, good.Controller);
        Assert.Same(recipient, upkeep.Controller);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotKeepsItsGoodCreatureAndGivesAwayALethalUpkeep(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var own = Put(game, game.Alice, "Craw Wurm");
        var recipient = game.Players[^1];
        var spell = game.Place(game.Alice, "Wrong Turn", ZoneType.Hand);
        Put(game, recipient, "Ornithopter");
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "CCU");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var djinn = Put(game, game.Alice, "Benthic Djinn");
        recipient.SetLifeTotal(2);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        Assert.Same(game.Alice, own.Controller);
        Assert.Same(recipient, djinn.Controller);
    }

    [Theory]
    [InlineData("Donate", "Island", false)]
    [InlineData("Harmless Offering", "Mountain", true)]
    public async Task FourSeededBotsPlayOnAfterTheGift(string name, string land, bool client)
    {
        const int seed = 7621;
        var stock = new TestSeat(Deck: Enumerable.Repeat("Wastes", 12).ToArray());
        using var game = new TestGame(stock, stock, stock, seed, dave: stock with { Life = 2 }, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, (i % 2 == 0) == client
                ? BotSeat.Create(seat, "Default", seed + i, "heuristic")
                : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));
        }

        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        var djinn = Put(game, game.Alice, "Benthic Djinn");
        var recipient = game.Players[^1];
        Put(game, recipient, "Ornithopter");
        var cast = game.Record<SpellCastEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 12).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        var gift = Assert.Single(cast, entry => entry.Spell.Card == spell);
        Assert.Equal<object>([recipient, djinn], Assert.IsType<StackSpell>(gift.Spell).ChosenTargets);
        Assert.False(recipient.IsInGame);
    }
}
