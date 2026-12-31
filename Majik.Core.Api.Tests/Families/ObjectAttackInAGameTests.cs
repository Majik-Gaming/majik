using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ObjectAttackInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CaltropsHitsEachDeclaredAttackerButNoCreaturePutAttacking(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), playersGame: true);
        var source = game.Place(game.Bob, "Caltrops");
        var garrison = (Permanent)game.Place(game.Alice, "Hanweir Garrison");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        garrison.ClearSummoningSickness();
        bear.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(garrison, game.Bob), new(bear, game.Players[^1])]));
        var damage = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        var hits = damage.Where(hit => hit.SourceCard == source).ToArray();
        Assert.Equal(2, hits.Length);
        Assert.Contains(hits, hit => hit.TargetCard == garrison && hit.Amount == 1);
        Assert.Contains(hits, hit => hit.TargetCard == bear && hit.Amount == 1);
        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.Count(permanent => permanent.Name == "Human Token"));
    }
}
