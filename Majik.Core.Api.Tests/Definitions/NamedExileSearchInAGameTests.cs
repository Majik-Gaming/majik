using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class NamedExileSearchInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheStoneBrain_TheControllerCanSearchEvenWhenTheNameDoesNotMatch(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var brain = game.Place(game.Alice, "The Stone Brain");
        var hidden = game.Place(game.Bob, "Island", ZoneType.Library);
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CC");
        game.Script(game.Alice).QueueCardName("Grizzly Bears");
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        (await game.ActivateAsync(game.Alice, brain.Abilities.OfType<ActivatedAbility>().Single(), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        brain.Zone.Should().Be(ZoneType.Exile);
        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().BeEmpty();
        game.Script(game.Bob).LibraryPicksSeen.Should().BeEmpty();
        reveals.Should().NotContain(e => e.Viewers == null && e.Card == hidden);
        hidden.Zone.Should().Be(ZoneType.Library);
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        draws.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily("line.simple-activation", Scenario.Replacement, Partition = "named-exile-search")]
    public async Task TheStoneBrain_ChoosesAtMostFourAndOnlyDrawsForHandCardsThatReachedExile(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var brain = game.Place(game.Alice, "The Stone Brain");
        var grave = game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        var redirected = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var hand = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var library = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        var fifth = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.Services.Replacements.Register(new SendToGraveyard(redirected));
        var draws = game.Record<CardDrawnEvent>();
        var shuffle = game.Record<LibraryShuffledEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CC");
        game.Script(game.Alice).QueueCardName("Lightning Bolt");
        foreach (var choice in new[] { grave, redirected, hand, library })
            game.Script(game.Alice).QueueLibraryPick(options => options.Single(card => card == choice));

        (await game.ActivateAsync(game.Alice, brain.Abilities.OfType<ActivatedAbility>().Single(), game.Bob)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().HaveCount(4);
        game.Bob.Zones.Exile.GetCards().Should().BeEquivalentTo([grave, hand, library]);
        redirected.Zone.Should().Be(ZoneType.Graveyard);
        fifth.Zone.Should().NotBe(ZoneType.Exile);
        shuffle.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        draws.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
    }

    private sealed class SendToGraveyard(ICard card) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => true;
        public object Tag => this;
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.Card == card && intent.ToZone == ZoneType.Exile;
        public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent with { ToZone = ZoneType.Graveyard };
    }
}
