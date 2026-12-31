using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class LookAssignmentsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScatteredThoughtsKeepsTheChosenPairWithOneDecision(int seats)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(5).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var caster = game.Alice;
        var top = caster.Zones.Library.CardsView.ToArray();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var moves = game.Record<CardMovedEvent>();
        game.Script(caster).QueueChoice(options => options.Skip(2).Take(2).ToArray());

        await ScenarioKit.Cast(game, caster, "Scattered Thoughts", "3U");
        await game.ResolveAsync();

        caster.Zones.Hand.CardsView.Should().BeEquivalentTo(top.Skip(2).Take(2));
        caster.Zones.Library.CardsView.Should().Equal(top[4]);
        var libraryMoves = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
        libraryMoves.Should().HaveCount(4);
        libraryMoves[0].Simultaneous.Should().NotBeNull();
        libraryMoves.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, libraryMoves[0].Simultaneous));
        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard)
            .Select(move => move.ArrivedCard).Should().BeEquivalentTo(top.Take(2));
        var pick = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>()
            .Should().ContainSingle(choice => choice.Context.Reason == DecisionReason.LookedAt).Subject;
        pick.Options.Should().Equal(top.Take(4));
        pick.AtLeast.Should().Be(2);
        pick.AtMost.Should().Be(2);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    public async Task OrganHoarderWithAShortLibraryDoesNotAsk(int cards, int seats)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(cards).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var top = you.Zones.Library.CardsView.ToArray();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await ScenarioKit.Cast(game, you, "Organ Hoarder", "{3}{U}");
        await game.ResolveAsync();

        you.Zones.Hand.CardsView.Should().Equal(top);
        you.Zones.Library.CardsView.Should().BeEmpty();
        decisions.Entries.Should().NotContain(entry => entry.Decision.Context.Reason == DecisionReason.LookedAt);
    }
}
