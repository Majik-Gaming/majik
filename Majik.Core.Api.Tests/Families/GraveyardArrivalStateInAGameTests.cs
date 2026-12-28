using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardArrivalStateInAGameTests
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    public async Task BothBotsHoldAnEmptyRewardAndUseAnEligibleOne(int seats, bool clientBot, bool eligible)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Faith's Reward", ZoneType.Hand);
        var old = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var creature = game.Place(game.Alice, "Grizzly Bears");
        if (eligible) ScenarioKit.Leave(game, creature);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Plains");
        IPlayerAgent bot = Bot(game.Alice, clientBot);
        game.SetAgent(game.Alice, bot);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var action = await bot.ChoosePriorityActionAsync(game.Context());

        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        if (!eligible)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    public async Task BothBotsCastTheBodyAndCopyTheBestEligibleCreature(int seats, bool clientBot, bool eligible)
    {
        using var game = Table(seats);
        var ezri = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Ezri Dax, Newly Joined", ZoneType.Hand));
        var small = game.Place(game.Alice, "Llanowar Elves");
        game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard);
        ScenarioKit.Leave(game, small);
        if (eligible) ScenarioKit.Leave(game, game.Place(game.Alice, "Hill Giant"));
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        IPlayerAgent bot = Bot(game.Alice, clientBot);
        game.SetAgent(game.Alice, bot);
        var action = await bot.ChoosePriorityActionAsync(game.Context());
        Assert.Same(ezri, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Equal(eligible ? 3 : 2, ezri.GetEffectivePower());
        Assert.Equal(ZoneType.Battlefield, ezri.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CardsAreReturnedAtMostOnceInOneEvent(int recentCount)
    {
        using var game = Table(4);
        var recent = Enumerable.Range(0, recentCount).Select(_ => game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var history = Enumerable.Range(0, 200 - recentCount)
            .Select(_ => game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        foreach (var card in recent) ScenarioKit.Leave(game, card);
        var moved = game.Record<CardMovedEvent>();

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        var returns = moved.Where(move => move.FromZone == ZoneType.Graveyard).ToList();
        Assert.Equal(recentCount, returns.Count);
        Assert.Equal(recentCount, returns.Select(move => move.ArrivedCard).Distinct().Count());
        Assert.True(returns.Select(move => move.Simultaneous).Distinct().Count() <= 1);
        Assert.All(history, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.All(recent, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ForkCopiesTheRecordAndASecondMoveOnlyChangesItsOwnOffer(int seats)
    {
        using var game = Table(seats);
        var living = game.Place(game.Alice, "Grizzly Bears");
        var recent = game.Place(game.Alice, "Hill Giant");
        ScenarioKit.Leave(game, recent);
        var rollback = game.Services.TurnState.RememberForReversal();
        ScenarioKit.Leave(game, living);

        var ezri = game.Place(game.Alice, "Ezri Dax, Newly Joined", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(choices =>
        {
            Assert.Equal(2, choices.Count);
            var sandbox = SandboxGame.From(game.Players, new GameRandom(9),
                _ => new ScriptedAgent { PlainAnswers = true }, liveTurnState: game.Services.TurnState,
                cardRepo: EmbeddedCardRepository.Shared);
            var copy = sandbox.State.PlayerFor(game.Alice);
            var old = Assert.IsAssignableFrom<Card>(sandbox.State.CardMap[recent.InstanceId]);
            var other = Assert.IsAssignableFrom<Card>(sandbox.State.CardMap[living.InstanceId]);
            var line = new CopySources(ZoneType.Graveyard, CopyFrom.You, [new CopyKind(CardType.Creature)])
            {
                Filter = new ObjectFilter.GraveyardArrival(ZoneType.Battlefield),
            };
            Assert.Equal(2, line.CandidatesFor(copy, ezri).Count);
            using (sandbox.Game.EnterScope())
                sandbox.Game.Services.Zones.MoveCard(old, ZoneType.Graveyard, ZoneType.Exile);
            Assert.Same(other, Assert.Single(line.CandidatesFor(copy, ezri)));
            Assert.Equal(ZoneType.Graveyard, recent.Zone);
            return recent;
        });
        game.AddMana(game.Alice, "1W");
        Assert.True(await game.CastAsync(game.Alice, ezri));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ezri.Zone);

        rollback();
        Assert.True(game.Services.TurnState.WasPutIntoGraveyardThisTurn(recent.Ref, ZoneType.Battlefield));
        Assert.False(game.Services.TurnState.WasPutIntoGraveyardThisTurn(living.Ref, ZoneType.Battlefield));
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }
}
