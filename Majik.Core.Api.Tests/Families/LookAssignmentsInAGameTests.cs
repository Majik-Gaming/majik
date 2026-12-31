using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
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
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task RedirectingOnePlacementDoesNotChangeTheOtherAssignments(int seats, bool redirectKept)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(5).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var top = you.Zones.Library.CardsView.ToArray();
        var redirected = top[redirectKept ? 2 : 0];
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.FromZone == ZoneType.Library && ReferenceEquals(move.Card, redirected),
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Script(you).QueueChoice(options => options.Skip(2).Take(2).ToArray());
        var moves = game.Record<CardMovedEvent>();

        var spell = await ScenarioKit.Cast(game, you, "Scattered Thoughts", "{3}{U}");
        await game.ResolveAsync();

        you.Zones.Hand.CardsView.Should().Equal(top.Skip(2).Take(2).Where(card => card != redirected));
        you.Zones.Graveyard.CardsView.Should().BeEquivalentTo(top.Take(2).Where(card => card != redirected).Append(spell));
        you.Zones.Exile.CardsView.Should().Equal(redirected);
        var fromLibrary = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
        fromLibrary.Should().HaveCount(4);
        fromLibrary[0].Simultaneous.Should().NotBeNull();
        fromLibrary.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, fromLibrary[0].Simultaneous));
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

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MemoryDelugeCountsPaidTaxAndACopyHasNoPayment(int seats)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var other = game.Bob;
        var top = you.Zones.Library.CardsView.Take(5).ToArray();
        var otherLibrary = other.Zones.Library.CardsView.ToArray();
        game.Place(you, "Thorn of Amethyst");
        var copy = game.Place(other, "Reverberate", ZoneType.Hand);
        game.AddMana(other, "{1}{R}{R}");
        game.Script(you).QueueChoice(offered =>
        {
            offered.Should().Equal(top);
            return offered.TakeLast(2).ToArray();
        });

        await ScenarioKit.Cast(game, you, "Memory Deluge", "{3}{U}{U}");
        (await game.CastAsync(other, copy, [game.Services.Stack.Top!])).Should().BeTrue();
        await game.ResolveAsync();

        you.Zones.Hand.CardsView.Should().BeEquivalentTo(top.TakeLast(2));
        other.Zones.Library.CardsView.Should().Equal(otherLibrary);
        other.Zones.Hand.CardsView.Should().BeEmpty();
    }

    [Fact]
    public async Task AFreeMemoryDelugeDoesNotLookAtAnyCards()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var you = game.Alice;
        var all = you.Zones.Library.CardsView.ToArray();
        var spell = game.Place(you, "Memory Deluge", ZoneType.Hand);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        using (game.Game.EnterScope())
            (await game.Context(you).CastWhileResolving!(you, spell, EffectCast.WithoutPaying(), CancellationToken.None))
                .Should().BeTrue();
        await game.ResolveAsync();

        you.Zones.Library.CardsView.Should().Equal(all);
        you.Zones.Hand.CardsView.Should().BeEmpty();
        decisions.Entries.Should().NotContain(entry => entry.Decision.Context.Reason == DecisionReason.LookedAt);
    }
}
