using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DepartureConditionBotVisibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHiddenHandAndLibraryDoNotChangeTheCounterChoice(bool client)
    {
        var first = await Play("Forest", "Swamp", client);
        var second = await Play("Plains", "Island", client);
        Assert.Equal(first, second);
        Assert.True(first.Reward > 0);
        Assert.Equal(ZoneType.Graveyard, first.Destination);
        Assert.True(first.EnemyWasFirst);
        Assert.Equal(1, first.FriendlyCounters);
    }

    [Fact]
    public async Task LegalTargetsHaveNoCounterRewardUnderSolemnity()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Blowfly Infestation");
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var target = (Permanent)game.Place(game.Bob, "Memnite");
        leaving.Counters.Add(CounterType.MinusOneMinusOne, 1);
        Assert.True(game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points > 0);
        game.Place(game.Bob, "Solemnity");
        Assert.Equal(0, game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points);
        game.Script(game.Alice).OtherTargets = prompt =>
        {
            Assert.Contains(target, prompt.LegalCandidates);
            return [target];
        };

        DiesDrawProof.Kill(game, leaving);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(0, target.Counters.Count(CounterType.MinusOneMinusOne));
    }

    private static async Task<(double Reward, ZoneType Destination, bool EnemyWasFirst, int FriendlyCounters)> Play(string hand, string library, bool client)
    {
        const int seed = 271;
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]),
            bob: new(Deck: [library, library]), seed: seed);
        game.Place(game.Bob, hand, ZoneType.Hand);
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        game.Place(game.Alice, "Blowfly Infestation");
        var leaving = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Bob, "Memnite");
        leaving.Counters.Add(CounterType.MinusOneMinusOne, 1);

        var targets = new List<ICard>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added => targets.Add(added.Target));
        var reward = game.Services.Triggers.WatchedDeparture(leaving, game.Alice).Points;
        DiesDrawProof.Kill(game, leaving);
        await game.ResolveAsync();
        return (reward, enemy.Zone, targets.First() == enemy, ally.Counters.Count(CounterType.MinusOneMinusOne));
    }
}
