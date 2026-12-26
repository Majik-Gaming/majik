using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("mandatory destinations and private choices at two and four seats")]
public sealed class LookAndDistributeInAGameTests
{
    [Theory]
    [InlineData("Moment of Truth", "1U", 2, ZoneType.Graveyard)]
    [InlineData("Moment of Truth", "1U", 4, ZoneType.Graveyard)]
    [InlineData("Telling Time", "1U", 2, ZoneType.Library)]
    [InlineData("Telling Time", "1U", 4, ZoneType.Library)]
    [InlineData("Sleight of Hand", "U", 2, ZoneType.None)]
    [InlineData("Sleight of Hand", "U", 4, ZoneType.None)]
    public async Task DistributesTheLookedAtCards(string name, string mana, int seats, ZoneType second)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(4).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.Place(you, "Psychosis Crawler", ZoneType.Battlefield);
        var alreadyHeld = game.Place(you, "Plains", ZoneType.Hand);
        var lives = game.Players.Select(player => player.LifeTotal).ToArray();
        var original = you.Zones.Library.CardsView.ToArray();
        var two = mana == "U";
        var hand = original[two ? 1 : 2];
        var drawn = game.Record<CardDrawnEvent>();
        var keywords = game.Record<KeywordActionEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(you).QueueLibraryPick(_ => hand);
        if (!two) game.Script(you).QueueLibraryPick(_ => original[0]);

        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        you.Zones.Hand.CardsView.Should().Equal(alreadyHeld, hand);
        you.Zones.Library.CardsView.Should().Equal(two ? new[] { original[2], original[3], original[0] }
            : second == ZoneType.Library ? [original[0], original[3], original[1]] : [original[3], original[1]]);
        you.Zones.Graveyard.CardsView.Contains(original[0]).Should().Be(second == ZoneType.Graveyard);
        drawn.Should().BeEmpty();
        keywords.Should().BeEmpty();
        game.Players.Select(player => player.LifeTotal).Should().Equal(lives);
        var picks = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(pick => pick.Context.Reason == DecisionReason.LookedAt).ToArray();
        picks.Should().HaveCount(two ? 1 : 2).And.OnlyContain(pick => !pick.Optional);
        picks[0].Options.Should().Equal(original.Take(two ? 2 : 3));
        if (!two) picks[1].Options.Should().Equal(original.Take(2));
    }
}
