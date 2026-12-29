using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 101.4, 102.2, 115.1 and 119.3. The printed life instructions include the third seat wherever they name it.</summary>
public sealed class ThreeSeatLifeRecipientTests
{
    private const OpponentWordings Each = OpponentWordings.EachPlayer;

    [Theory]
    [ThreeSeatCase("Blood-Toll Harpy", 2, Each, -1, 0)]
    [ThreeSeatCase("Centaur Peacemaker", 1, Each, 4, 0)]
    [ThreeSeatCase("Conciliator's Duelist", 1, Each, -1, 1)]
    [ThreeSeatCase("Howling Banshee", 2, Each, -3, 0)]
    [ThreeSeatCase("Maggot Carrier", 1, Each, -1, 0)]
    [ThreeSeatCase("Rabid Bloodsucker", 2, Each, -2, 0)]
    public async Task EntryChangesEachPlayersLife(string name, int delta, int draws)
    {
        using var game = new TestGame(carol: new());
        for (var i = 0; i < draws; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var changes = game.Record<LifeChangedEvent>();
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        EachChanges(game, changes, delta);
        Assert.Equal(draws, game.Alice.Zones.Hand.CardsView.Count);
    }

    [Theory]
    [ThreeSeatCase("Caustic Hound", 1, Each, -4)]
    [ThreeSeatCase("Deathcurse Ogre", 1, Each, -3)]
    [ThreeSeatCase("Soulcage Fiend", 1, Each, -3)]
    public async Task DeathChangesEachPlayersLife(string name, int delta)
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, name);
        var changes = game.Record<LifeChangedEvent>();
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        EachChanges(game, changes, delta);
    }

    [Theory]
    [ThreeSeatCase("Crushing Disappointment", 1, Each, "3B")]
    [ThreeSeatCase("Risky Shortcut", 1, Each, "2B")]
    public async Task ASpellChangesEachPlayersLifeAndDrawsForItsCaster(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var first = game.Place(game.Alice, "Island", ZoneType.Library);
        var second = game.Place(game.Alice, "Forest", ZoneType.Library);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var changes = game.Record<LifeChangedEvent>();
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        EachChanges(game, changes, -2);
        Assert.Equal(2, game.Alice.Zones.Hand.CardsView.Count);
        Assert.Contains(first, game.Alice.Zones.Hand.CardsView);
        Assert.Contains(second, game.Alice.Zones.Hand.CardsView);
    }

    [Theory]
    [ThreeSeatCase("Orzhov Guildmage", 2, Each, "2B", 1, -1, false)]
    [ThreeSeatCase("Skirsdag Supplicant", 1, Each, "B", 0, -2, true)]
    [ThreeSeatCase("Spiteflame Witch", 1, Each, "BR", 0, -1, false)]
    public async Task AnActivationChangesEachPlayersLife(string name, string mana, int index, int delta, bool discards)
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, name);
        var fodder = game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetTurn(game.Alice, turn: 2);
        var changes = game.Record<LifeChangedEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().ElementAt(index)));
        await game.ResolveAsync();
        EachChanges(game, changes, delta);
        Assert.Equal(discards ? ZoneType.Graveyard : ZoneType.Hand, fodder.Zone);
    }

    [Fact]
    [ThreeSeatProof("Soldevi Steam Beast", 1, OpponentWordings.TargetOpponent)]
    public async Task TapCanGiveLifeToTheThirdSeat()
    {
        using var game = new TestGame(carol: new());
        var beast = (Permanent)game.Place(game.Alice, "Soldevi Steam Beast");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var changes = game.Record<LifeChangedEvent>();
        using (game.Game.EnterScope()) Assert.True(Fx.Tap(beast, game.Alice));
        await game.ResolveAsync();
        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal([game.Bob, game.Carol], offered.OfType<Player>());
        Assert.Same(game.Carol, Assert.Single(changes).Player);
        Assert.Equal(22, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Shattered Angel", 2, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsLandOffersLifeAtEntry()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Shattered Angel");
        game.Script(game.Alice).QueueYesNo(true);
        var changes = game.Record<LifeChangedEvent>();
        await game.EnterAsync(game.Alice, "Forest");
        await game.EnterAsync(game.Carol, "Forest");
        await game.ResolveAsync();
        Assert.Single(game.Script(game.Alice).YesNoAsked);
        Assert.Same(game.Alice, Assert.Single(changes).Player);
        Assert.Equal(23, game.Alice.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Thoughtleech", 1, OpponentWordings.AnOpponent)]
    public async Task TappingTheThirdSeatsIslandOffersLife()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Thoughtleech");
        var yours = (Permanent)game.Place(game.Alice, "Island");
        var thirdSeats = (Permanent)game.Place(game.Carol, "Island");
        game.Script(game.Alice).QueueYesNo(true);
        var changes = game.Record<LifeChangedEvent>();
        using (game.Game.EnterScope())
        {
            Assert.True(Fx.Tap(yours, game.Alice));
            Assert.True(Fx.Tap(thirdSeats, game.Carol));
        }
        await game.ResolveAsync();
        Assert.Single(game.Script(game.Alice).YesNoAsked);
        Assert.Same(game.Alice, Assert.Single(changes).Player);
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    private static void EachChanges(TestGame game, IReadOnlyList<LifeChangedEvent> changes, int delta)
    {
        Assert.Equal(game.Players, changes.Select(change => change.Player));
        Assert.All(changes, change => Assert.Equal(delta, change.NewLife - change.PreviousLife));
    }
}
