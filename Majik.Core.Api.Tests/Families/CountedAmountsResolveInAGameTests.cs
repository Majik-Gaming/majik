using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// An amount counted as a spell or ability resolves (CR 608.2h): the number is what the board holds then, not what it
/// held when the spell was cast or the ability went on the stack. Nothing counted does nothing (CR 121.2, 119.10), and
/// a line with a word the reader does not know stays refused whole.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountedAmountsResolveInAGameTests
{
    private const string Bears = "Grizzly Bears";

    private static TestGame NewGame(int seats) =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null,
            dave: seats > 3 ? new TestSeat(Deck: ScenarioKit.Library) : null, playersGame: true);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellCountsAsItResolves_AfterAResponseRemovedOne(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var mine = Enumerable.Range(0, 3).Select(_ => game.Place(game.Alice, Bears)).ToList();
        game.Place(game.Bob, Bears);
        var spell = game.Place(game.Alice, "Festival of Trokin", ZoneType.Hand);
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "{W}");
        game.AddMana(game.Bob, "{R}");
        var life = game.Alice.LifeTotal;

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        (await game.CastAsync(game.Bob, shock, mine[0])).Should().BeTrue();
        await game.ResolveAsync();

        mine[0].Zone.Should().Be(ZoneType.Graveyard);
        (game.Alice.LifeTotal - life).Should().Be(4, "two creatures are left as it resolves, and only yours count");
    }

    [Fact]
    public async Task ACountOfNothingDrawsNothing_AndIsNoDraw()
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "Airborne Aid", ZoneType.Hand);
        game.AddMana(game.Alice, "{3}{U}");
        var draws = game.Record<CardDrawnEvent>();
        var library = game.Alice.Zones.Library.Count;

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Graveyard);
        draws.Should().BeEmpty();
        game.Alice.Zones.Library.Count.Should().Be(library);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCountBasedOnGreatestPowerMakesNoneAfterTheLastCreatureLeaves(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        game.SetTurn(you);
        var creature = game.Place(you, Bears);
        game.Place(opponent, "Ancient Brontodon");
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, you, "Fungal Sprouting", "3G");
        await ScenarioKit.Cast(game, opponent, "Shock", "R", creature);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.DoesNotContain(moves, move => move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { IsToken: true });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachOpponentStillPlayingLosesTheOneNumber(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Throne of the God-Pharaoh");
        foreach (var seat in game.Players)
        {
            var tapped = ReferenceEquals(seat, game.Alice) ? 3 : 1;
            for (var i = 0; i < tapped; i++) ((Permanent)game.Place(seat, Bears)).Tap();
        }
        game.Place(game.Alice, Bears);
        var gone = seats > 2 ? game.Players[2] : null;
        if (gone is not null)
        {
            gone.LoseLife(gone.LifeTotal);
            game.CheckStateBasedActions();
        }
        var before = game.Players.ToDictionary(p => p, p => p.LifeTotal);
        var changes = game.Record<LifeChangedEvent>();

        await game.BeginStepAsync(StepStateType.End);

        foreach (var seat in game.Players)
        {
            var lost = ReferenceEquals(seat, game.Alice) || ReferenceEquals(seat, gone) ? 0 : 3;
            (before[seat] - seat.LifeTotal).Should().Be(lost, seat.Name);
        }
        changes.Should().HaveCount(seats - 1 - (gone is null ? 0 : 1), "each opponent loses once");
    }

    [Theory]
    [InlineData("Draw a card for each creature you control.")]
    [InlineData("You gain 2 life for each creature you control.")]
    [InlineData("You gain life equal to the number of creatures you control.")]
    public void ALineWithOneMoreWordIsRefusedWhole(string line)
    {
        var family = FamilyRegistry.Reader<InstructionSpellFamily>();
        var card = new CardEntity { Name = "Counted Fixture", TypeLine = "Sorcery", ManaCost = "{1}", OracleText = line };
        family.Reads(card, line).Should().BeTrue();

        foreach (var longer in new[] { " this turn.", " that attacked this turn.", " with flying you don't own." })
        {
            var text = line[..^1] + longer;
            family.Reads(new CardEntity { Name = card.Name, TypeLine = "Sorcery", ManaCost = "{1}", OracleText = text }, text)
                .Should().BeFalse(text);
        }
    }

    /// <summary>Amounts that wait for their own reading: a line that prints one is not read, by any family of its frame.</summary>
    [Theory]
    [InlineData("Draw a card for each attacking creature you control.")]
    [InlineData("You gain 1 life for each attacking creature you control.")]
    [InlineData("Draw a card for each creature sacrificed this way.")]
    [InlineData("You gain life equal to the number of cards discarded this way.")]
    [InlineData("Draw X cards, where X is the number of creatures you control.")]
    [InlineData("You gain X life, where X is the number of creatures you control.")]
    [InlineData("You gain life equal to the greatest toughness among creatures you control.")]
    [InlineData("Draw a card for each opponent you have.")]
    [InlineData("You gain 1 life for each creature your opponents control.")]
    [InlineData("Target player loses 1 life for each creature you control.")]
    [InlineData("Target opponent loses life equal to the number of creatures you control.")]
    public void AnAmountWithNoReadingYet_IsRefused(string line)
    {
        var card = new CardEntity { Name = "Counted Fixture", TypeLine = "Sorcery", ManaCost = "{1}", OracleText = line };
        FamilyRegistry.Reader<InstructionSpellFamily>().Reads(card, line).Should().BeFalse();
        var trigger = "When this creature enters, " + char.ToLowerInvariant(line[0]) + line[1..];
        var creature = new CardEntity { Name = "Counted Fixture", TypeLine = "Creature", ManaCost = "{1}", OracleText = trigger };
        FamilyRegistry.Reader<TriggeredLineFamily>().Reads(creature, trigger).Should().BeFalse();
    }
}
