using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever an opponent draws a card except the first one they draw in each of their draw steps" (CR 504.1,
/// 603.2) and the entry joined to it, on Orcish Bowmasters: the draw itself says whether it was that first card.</summary>
public sealed class DrawStepTriggersInAGameTests
{
    private const string Bowmasters = "Orcish Bowmasters";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryOpponentDrawButTheFirstOfTheirDrawStepTriggers(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, Bowmasters);
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        await Draw(game, game.Bob, 1, target: game.Bob);
        Assert.Equal(19, game.Bob.LifeTotal);

        await game.BeginStepAsync(StepStateType.Draw);
        await Draw(game, game.Bob, 1);
        Assert.Equal(19, game.Bob.LifeTotal);

        // Three cards: three triggers, each with a target of its own.
        game.Script(you).QueueTargets([game.Bob]);
        game.Script(you).QueueTargets([game.Bob]);
        await Draw(game, game.Bob, 3, target: game.Bob);
        Assert.Equal(16, game.Bob.LifeTotal);
        var army = Assert.Single(Armies(you));
        Assert.Equal(4, ((Creature)army).Power);

        // Your own draw in an opponent's draw step is no event of the line.
        await Draw(game, you, 1);
        Assert.Equal(16, game.Bob.LifeTotal);

        // CR 504.1: the next draw step has a first card of its own.
        await game.BeginStepAsync(StepStateType.Draw);
        await Draw(game, game.Bob, 1);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OneThatEntersAfterTheFirstDrawSeesTheNextOne(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var archer = (Permanent)game.Place(you, Bowmasters, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.Draw);
        await Draw(game, game.Bob, 1);

        game.Script(you).QueueTargets([game.Bob]);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(archer, ZoneType.Hand, ZoneType.Battlefield, you);
        await game.ResolveAsync();
        Assert.Equal(19, game.Bob.LifeTotal);

        await Draw(game, game.Bob, 1, target: game.Bob);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    // CR 504.1: only the player whose draw step it is has a first card there.
    [Fact]
    public async Task ADrawInAnotherPlayersDrawStepTriggers()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        game.Place(game.Alice, Bowmasters);
        game.SetTurn(game.Carol, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.Draw);

        await Draw(game, game.Bob, 1, target: game.Bob);
        await Draw(game, game.Carol, 1);

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(1, ((Creature)Assert.Single(Armies(game.Alice))).Power);
    }

    // CR 504.1: a copy of the game made before the first card of the step exempts it, one made after it does not.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ACopyOfTheGameKnowsWhetherTheFirstCardWasDrawn(int seats, bool drawn)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        await game.BeginStepAsync(StepStateType.Draw);
        if (drawn) await Draw(game, game.Bob, 1);

        // The copy goes on inside the step it was made in, as a bot's look ahead does, and Bob draws two there.
        var fork = SandboxGame.From(game.Players, new GameRandom(1), player =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (player.Id == game.Bob.Id)
            {
                agent.QueuePriorityAt(StepStateType.Draw, _ =>
                {
                    Fx.DrawCardsForTests(player, 2);
                    return PriorityAction.Pass;
                });
            }
            return agent;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var draws = new List<CardDrawnEvent>();
        fork.Game.Services.EventBus.Subscribe<CardDrawnEvent>(draws.Add);

        await fork.ResumeAsync(PhaseStateType.PreCombatMain, fork.Game.Players[1], game.Game.TurnNumber,
            game.Game.TurnNumber, within: StepStateType.Draw);

        Assert.Equal([!drawn, false], draws.Select(draw => draw.FirstOfDrawStep));
    }

    // CR 603.2d: what stops or doubles entries reads the joined ability's entry alone.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task TheEntryIsStoppedOrDoubledAndTheDrawIsNot(int seats, bool doubled)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        if (doubled) await game.EnterAsync(you, "Panharmonicon");
        // By hand: the pool's Torpor Orb wires nothing (majik#5310).
        else game.Enter(game.Bob, TorporOrbFactory.Create(game.Bob, game.Services.Triggers, game.Services.EventBus));
        for (var i = 0; doubled && i < 2; i++) game.Script(you).QueueTargets([game.Bob]);

        await game.EnterAsync(you, Bowmasters);
        await game.ResolveAsync();
        Assert.Equal(doubled ? 18 : 20, game.Bob.LifeTotal);

        await Draw(game, game.Bob, 1, target: game.Bob);
        Assert.Equal(doubled ? 17 : 19, game.Bob.LifeTotal);
    }

    private static IEnumerable<Permanent> Armies(Player player) => player.Zones.Battlefield.GetCards().OfType<Permanent>()
        .Where(permanent => permanent.HasSubtype(CardSubtype.Army));

    private static async Task Draw(TestGame game, Player player, int count, object? target = null)
    {
        if (target is not null) game.Script(game.Alice).QueueTargets([target]);
        using (game.Game.EnterScope()) Assert.Equal(count, Fx.DrawCardsForTests(player, count).Count);
        await game.ResolveAsync();
    }
}
