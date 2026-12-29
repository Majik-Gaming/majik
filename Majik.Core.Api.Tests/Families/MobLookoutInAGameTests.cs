using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MobLookoutInAGameTests
{
    [Theory]
    [InlineData(2, "Grizzly Bears", true, 1)]
    [InlineData(4, "Forest", true, 0)]
    [InlineData(4, "Grizzly Bears", false, 0)]
    public async Task OnlyTheChosenLegalCreatureConnives(int seats, string draw, bool legal, int counters)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var top = game.Place(game.Alice, draw, ZoneType.Library);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponent = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);
        var source = game.Enter(game.Alice, "Mob Lookout");
        await CounterAbilityGame.PutPending(game, game.Alice);
        var choice = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(target, choice.LegalCandidates);
        Assert.Contains(source, choice.LegalCandidates);
        Assert.DoesNotContain(opponent, choice.LegalCandidates);

        if (!legal) game.Leave(target, ZoneType.Exile);
        var actions = game.Record<KeywordActionEvent>();
        await game.ResolveAsync();

        Assert.Equal(legal ? ZoneType.Graveyard : ZoneType.Library, top.Zone);
        Assert.Equal(counters, target.Counters.Count(CounterType.PlusOnePlusOne));
        if (legal) Assert.Equal(target.Ref, Assert.Single(actions).Subject);
        else Assert.Empty(actions);
    }
}
