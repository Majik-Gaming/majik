using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class InsertedCombatUntapBotTests
{
    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("mcts", false)]
    [InlineData("heuristic", true)]
    [InlineData("mcts", true)]
    public async Task BothBotsUseTheUpkeepOfferWhenTheyCanAttackThatTurn(string strategy, bool removeAttacker)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var card = game.Place(alice, InsertedCombatUntapInAGameTests.WorldAtWar, ZoneType.Hand);
        var giant = game.Place(alice, "Hill Giant");
        for (var i = 0; i < 5; i++) game.Place(alice, "Mountain");
        game.SetAgent(alice, BotSeat.Create(alice, "Burn", 1, strategy));
        var casts = game.Record<SpellCastEvent>();
        var credits = new List<int>();
        var steps = game.Record<StepStartedEvent>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.Player == alice && e.StepType == StepStateType.PreCombatMain && card.Zone == ZoneType.Hand)
                credits.Add(CastJudge.ReboundValue(game.Context(alice), card));
        });

        await game.RunTurnAsync(alice);

        Assert.Equal([1], credits);
        Assert.Equal(ZoneType.Exile, card.Zone);
        Assert.Equal(14, game.Bob.LifeTotal);
        if (removeAttacker) game.Leave(giant, ZoneType.Graveyard);
        await game.RunTurnAsync(game.Bob, turn: 3);
        await game.RunTurnAsync(alice, turn: 4);

        Assert.Equal(removeAttacker ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
        Assert.Equal(removeAttacker ? 1 : 2, casts.Count(e => e.Spell.Card == card));
        Assert.Equal(removeAttacker ? 3 : 4, steps.Count(e => e.Player == alice && e.StepType == StepStateType.BeginningOfCombat));
        Assert.Equal(removeAttacker ? 14 : 8, game.Bob.LifeTotal);
    }
}
