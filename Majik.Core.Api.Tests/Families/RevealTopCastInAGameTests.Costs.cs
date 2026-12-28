using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopCastInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TheFreeCastStillPaysItsMandatoryDiscard(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Cathartic Reunion", "Forest", "Island", "Plains"]));
        var you = game.Alice;
        var reunion = you.Zones.Library.CardsView[0];
        var first = game.Place(you, "Memnite", ZoneType.Hand);
        var second = game.Place(you, "Ornithopter", ZoneType.Hand);
        game.Place(you, "Mountain");
        game.Place(you, "Forest");
        game.Script(you).QueueChoice(_ => [first, second]);
        var casts = game.Record<SpellCastEvent>();
        var draws = game.Record<CardDrawnEvent>();

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(reunion, Assert.Single(casts).Spell.Card);
        Assert.Equal(3, draws.Count);
        Assert.Contains(first, you.Zones.Graveyard.CardsView);
        Assert.Contains(second, you.Zones.Graveyard.CardsView);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task AFreeSpellMayBeKicked(int seats, bool kick)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Vines of Vastwood", "Forest"]));
        var you = game.Alice;
        game.Place(you, "Forest");
        var bear = (Creature)game.Place(you, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(you, "{G}");
        game.Script(you).QueueMode(kick ? 1 : 0);
        game.Script(you).QueueTargets([bear]);

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Equal(1, Assert.Single(casts).AnnouncedManaValue);
        Assert.Equal(kick ? 6 : 2, bear.GetEffectivePower());
        Assert.Equal(kick ? 0 : 1, you.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAvailableAlternativeCostCannotReplaceTheFreeCast(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Skewer the Critics", "Forest"]));
        var you = game.Alice;
        var skewer = you.Zones.Library.CardsView[0];
        var shock = game.Place(you, "Shock", ZoneType.Hand);
        game.Place(you, "Mountain");
        game.Place(you, "Forest");
        game.Place(you, "Plains");
        game.AddMana(you, "{R}{R}");
        game.Script(you).QueueTargets([game.Bob]);
        Assert.True(await game.CastAsync(you, shock));
        await game.ResolveAsync();
        var casts = game.Record<SpellCastEvent>();
        game.Script(you).QueueTargets([game.Bob]);

        game.Enter(you, Spock);
        await game.ResolveAsync();

        Assert.Same(skewer, Assert.Single(casts).Spell.Card);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(1, you.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellAtTheUpdatedLimitIsCastAfterTheSourceAndAnOldLandLeave(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Hill Giant"]), new(Deck: ["Grizzly Bears", "Grizzly Bears"]));
        var original = game.Bob.Zones.Library.CardsView[0];
        var oldLand = game.Place(game.Bob, "Mountain");
        var spock = game.Place(game.Alice, Spock, ZoneType.Hand);
        game.Game.Place(game.Bob, spock, ZoneType.Hand);
        game.Services.Zones.MoveCard(spock, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
        Assert.Same(game.Alice, spock.Owner);
        Assert.Same(game.Bob, spock.Controller);
        game.Leave(spock, ZoneType.Graveyard);
        game.Leave(oldLand, ZoneType.Graveyard);
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Island");
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        Assert.Equal(2, Assert.Single(casts).AnnouncedManaValue);
        Assert.Contains(original, game.Bob.Zones.Battlefield.CardsView);
        Assert.Single(game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACloneAttackGetsItsOwnControllersLibrary(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Island"]), new(Deck: ["Plains"]));
        var source = game.Place(game.Bob, Spock);
        game.Script(game.Alice).QueueFromPile(source);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        var reveals = game.Record<CardRevealedEvent>();

        await new SelfAttackEventGame().Cause(game, game.Alice, clone, "Whenever this creature attacks", () => _ => { });

        Assert.Equal(new[] { "Hill Giant", "Island" }, reveals.Select(reveal => reveal.Card.Name));
        Assert.All(reveals, reveal => Assert.Same(game.Alice, reveal.Player));
        Assert.Single(game.Bob.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData("equal to or less than", "less than")]
    [InlineData("that spell's", "that card's")]
    [InlineData("differently named lands", "lands")]
    [InlineData("onto the battlefield tapped", "onto the battlefield")]
    [InlineData("still on top of your library", "still in your library")]
    public void ChangedPrintedContinuationsAreUnread(string oldWords, string newWords)
    {
        var changed = RevealTopCastInstructionGame.Counted.Replace(oldWords, newWords, StringComparison.Ordinal);
        Assert.False(TriggerProductGame.Allowed("Whenever this creature enters or attacks", changed));
    }
}
