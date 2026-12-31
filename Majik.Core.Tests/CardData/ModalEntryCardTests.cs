using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class ModalEntryCardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CharmingPrinceCanKeepOrBottomTheFirstScryCard(bool bottom)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Forest", "Mountain"]));
        var top = game.Alice.Zones.Library.GetCards().ToArray();
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueScryDecision(bottom
            ? new ScryAction.ScryDecision([top[0]], [top[1]])
            : new ScryAction.ScryDecision([], [top[0], top[1]]));
        await game.EnterAsync(game.Alice, "Charming Prince");
        await game.ResolveAsync();

        Assert.Equal(bottom ? [top[1], top[2], top[0]] : top, game.Alice.Zones.Library.GetCards());
    }

    [Fact]
    public async Task DeceiverExarchCanUntapItsControllersCreature()
    {
        using var game = new TestGame();
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Island");
        own.Tap();
        other.Tap();
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueTargets([own]);
        await game.EnterAsync(game.Alice, "Deceiver Exarch");
        await game.ResolveAsync();

        var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(own, targets);
        Assert.DoesNotContain(other, targets);
        Assert.False(own.IsTapped);
        Assert.True(other.IsTapped);
    }

    [Theory]
    [InlineData("Sol Ring")]
    [InlineData("Glorious Anthem")]
    public async Task KnightOfAutumnCanDestroyEitherPrintedPermanentType(string name)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, name);
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, "Knight of Autumn");
        await game.ResolveAsync();

        Assert.DoesNotContain(bear, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Fact]
    public async Task KnightOfAutumnsCountersChangeItsPowerAndToughness()
    {
        using var game = new TestGame();
        game.Script(game.Alice).QueueMode(0);
        var knight = (Permanent)await game.EnterAsync(game.Alice, "Knight of Autumn");
        await game.ResolveAsync();

        Assert.Equal(2, knight.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal((4, 3), (knight.GetEffectivePower(), knight.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AvenSurveyorsChosenCounterModeTracksTheOriginalBattlefieldObject(bool blink)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueMode(0);
        var surveyor = (Permanent)await game.EnterAsync(game.Alice, "Aven Surveyor");
        var agents = game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player));
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, game.Context());

        if (blink)
        {
            game.Leave(surveyor, ZoneType.Exile);
            game.Services.Zones.MoveCard(surveyor, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            game.Script(game.Alice).QueueMode(1);
            game.Script(game.Alice).QueueTargets([target]);
        }
        else
        {
            game.Services.Effects.Register(ControlEffects.Gain(surveyor, game.Bob));
        }

        await game.ResolveAsync();
        Assert.Equal(blink ? 0 : 1, surveyor.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(blink ? ZoneType.Hand : ZoneType.Battlefield, target.Zone);
    }
}
