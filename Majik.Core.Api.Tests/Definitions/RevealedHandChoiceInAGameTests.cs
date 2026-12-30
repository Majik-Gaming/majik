using FluentAssertions;
using Majik.Bot;
using Majik.Core.Players.Agents;
using Majik.Core.Events;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class RevealedHandChoiceInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Thoughtseize_RevealsAHandOfLandsAndCostsTwoLife(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var land = game.Place(game.Bob, "Island", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var before = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        reveals.Should().ContainSingle().Which.Should().Match<CardRevealedEvent>(e =>
            e.Card == land && e.From == ZoneType.Hand && e.Viewers == null);
        discards.Should().BeEmpty();
        land.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(before - 2);
    }

    [Fact]
    public async Task Thoughtseize_RevealsEveryHandCardBeforeTheFirstNonlandIsDiscarded()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var forest = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var bear = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        int? revealsAtDiscard = null;
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => revealsAtDiscard = reveals.Count);
        var before = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        reveals.Select(entry => entry.Card).Should().BeEquivalentTo([forest, bolt, bear]);
        reveals.Should().OnlyContain(entry => entry.Player == game.Bob && entry.From == ZoneType.Hand
            && entry.Reason == "Thoughtseize" && entry.Viewers == null);
        revealsAtDiscard.Should().Be(3);
        game.Bob.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Should().BeSameAs(bolt);
        game.Alice.LifeTotal.Should().Be(before - 2);
    }

    [Fact]
    public async Task Thoughtseize_TargetsItsCasterWithAnEmptyHand()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var before = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();

        discards.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(before - 2);
    }

    [Fact]
    public async Task Thoughtseize_AnIllegalTargetStopsTheWholeSpell()
    {
        using var minimum = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var before = game.Alice.LifeTotal;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        reveals.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(before);
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task Thoughtseize_ADeclinedMandatoryChoiceStillDiscardsTheFirstNonland()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var land = game.Place(game.Bob, "Island", ZoneType.Hand);
        var first = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var second = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.Script(game.Alice).QueueFromRevealed((ICard?)null);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        first.Zone.Should().Be(ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Hand);
        second.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ThoughtKnotSeer_AnotherCreatureEnteringDoesNotRevealAHand()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Thought-Knot Seer");
        var held = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();

        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        reveals.Should().BeEmpty();
        held.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachBotKeepsItsRevealedHandChoice(bool desktop)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Thoughtseize", ZoneType.Hand);
        var cheap = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var expensive = game.Place(game.Bob, "Hill Giant", ZoneType.Hand);
        var land = game.Place(game.Bob, "Island", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        game.SetAgent(game.Alice, desktop
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 29))
            : new HeuristicBotAgent());

        await game.ResolveAsync();

        (desktop ? cheap : expensive).Zone.Should().Be(ZoneType.Graveyard);
        (desktop ? expensive : cheap).Zone.Should().Be(ZoneType.Hand);
        land.Zone.Should().Be(ZoneType.Hand);
    }
}
