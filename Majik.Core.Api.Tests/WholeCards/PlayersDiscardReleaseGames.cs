using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class PlayersDiscardReleaseGames
{
    [Theory]
    [InlineData("Stupor", 3, true)]
    [InlineData("Mind Sludge", 5, false)]
    public async Task AJoinedOrCountedDiscardResolvesInAFourBotGame(string name, int lands, bool desktop)
    {
        const int seed = 17;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var caster = Bot(game.Alice, desktop, seed);
        foreach (var (seat, index) in game.Players.Select((seat, index) => (seat, index)))
        {
            game.SetAgent(seat, index == 0 ? caster : Bot(seat, desktop == (index % 2 == 0), seed + index));
            game.Place(seat, "Grizzly Bears");
        }
        for (var land = 0; land < lands; land++) game.Place(game.Alice, "Swamp");
        foreach (var card in new[] { "Island", "Mountain", "Forest" }) game.Place(game.Bob, card, ZoneType.Hand);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var discards = game.Record<DiscardedEvent>();

        if (desktop)
        {
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, $"{lands - 1}B");
            var action = await caster.ChoosePriorityActionAsync(game.Context(game.Alice));
            Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
            Assert.True(await game.ActAsync(game.Alice, action));
            await game.ResolveAsync();
        }

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == spell);
        Assert.Equal(name == "Stupor" ? 2 : 3, discards.Count(discard => discard.Player == game.Bob));
    }

    [Theory]
    [InlineData(false, 2, true, false)]
    [InlineData(true, 2, true, false)]
    [InlineData(false, 4, true, false)]
    [InlineData(true, 4, true, false)]
    [InlineData(false, 4, true, true)]
    [InlineData(true, 4, true, true)]
    [InlineData(false, 4, false, false)]
    [InlineData(true, 4, false, false)]
    public async Task BothBotsAimStuporByPublicHandSizeOrHoldIt(bool desktop, int seats, bool opponentsHaveCards,
        bool swapUnseenCards)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Grizzly Bears");
        game.Place(foe, "Hill Giant");
        var spell = game.Place(you, "Stupor", ZoneType.Hand);
        if (opponentsHaveCards)
        {
            var hidden = swapUnseenCards ? new[] { "Grizzly Bears", "Lightning Bolt", "Counterspell" }
                : new[] { "Swamp", "Forest", "Island" };
            foreach (var name in hidden) game.Place(foe, name, ZoneType.Hand);
        }
        game.SetTurn(you);
        game.AddMana(you, "CCB");
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);

        var action = await agent.ChoosePriorityActionAsync(game.Context(you));
        if (!opponentsHaveCards)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        var discarded = game.Record<DiscardedEvent>();
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(2, discarded.Count);
        Assert.All(discarded, card => Assert.Same(foe, card.Player));
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, false)]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, true)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public async Task BothBotsUseTheBrokersDrawAndDiscardWhenItCanDeckAnOpponent(bool desktop, int seats, bool decks)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17);
        var you = game.Alice;
        var foe = game.Players[^1];
        var broker = (Permanent)game.Place(you, "Cephalid Broker");
        broker.ClearSummoningSickness();
        foreach (var player in game.Players)
        {
            game.Place(player, "Grizzly Bears");
            if (decks && player == foe) continue;
            for (var i = 0; i < 4; i++) game.Place(player, "Island", ZoneType.Library);
        }
        if (decks)
        {
            game.Place(foe, "Forest", ZoneType.Hand);
            game.Place(foe, "Swamp", ZoneType.Hand);
        }
        game.SetTurn(you);
        var agent = Bot(you, desktop, 17);
        game.SetAgent(you, agent);

        var action = await agent.ChoosePriorityActionAsync(game.Context(you));
        if (!decks)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }

        Assert.Same(broker, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        var discarded = game.Record<DiscardedEvent>();
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(2, discarded.Count);
        Assert.All(discarded, entry => Assert.Same(foe, entry.Player));
    }

    private static IPlayerAgent Bot(Player seat, bool desktop, int seed) => desktop
        ? new BotPlayerAgent(seat, new BotConfig("Discard", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
