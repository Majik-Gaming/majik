using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Primitives;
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

    private static IEnumerable<Permanent> Armies(Player player) => player.Zones.Battlefield.GetCards().OfType<Permanent>()
        .Where(permanent => permanent.HasSubtype(CardSubtype.Army));

    private static async Task Draw(TestGame game, Player player, int count, object? target = null)
    {
        if (target is not null) game.Script(game.Alice).QueueTargets([target]);
        using (game.Game.EnterScope()) Assert.Equal(count, Fx.DrawCardsForTests(player, count).Count);
        await game.ResolveAsync();
    }
}
