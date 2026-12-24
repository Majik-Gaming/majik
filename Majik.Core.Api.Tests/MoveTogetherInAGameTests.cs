using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rules 603.6a, 614.1: the objects one instruction moves are moved by one event. Observed in a real game: when the
/// first of them is announced, all of them have already moved; replacements still apply to each card.
/// </summary>
[Trait("NotAGuard", "plays named cards")]
public sealed class MoveTogetherInAGameTests
{
    private static TestGame Table(string[] library, int seats = 2)
    {
        var game = new TestGame(alice: new(Deck: library), bob: new(), carol: seats > 2 ? new() : null,
            dave: seats > 3 ? new() : null);
        foreach (var player in game.Players)
            game.AddMana(player, "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}");
        game.SetTurn(game.Alice);
        return game;
    }

    private static string[] Library(params string[] top) => [.. top, .. Enumerable.Repeat("Mountain", 20)];

    // How many of the named cards had moved to the zone when the first of them was announced.
    private static Func<int> WatchFirst(TestGame game, ZoneType to, string[] names)
    {
        int? seen = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (seen is null && e.ToZone == to && names.Contains(e.Card.Name))
                seen = game.Players.Sum(p => p.Zones.GetZone(to).GetCards().Count(c => names.Contains(c.Name)));
        });
        return () => seen ?? 0;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CollectedCompany_TheTwoCreaturesSeeEachOtherEnter(int seats)
    {
        using var game = Table(Library("Soul Warden", "Soul Warden"), seats);
        game.Script(game.Alice).QueueLibraryPick(found => found[0]);
        game.Script(game.Alice).QueueLibraryPick(found => found[0]);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Collected Company", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22, "each Soul Warden saw the other enter");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UginTheSpiritDragon_PutsCardsFromHandTogether_AfterDrawing(int seats)
    {
        using var game = Table(Library("Soul Warden", "Soul Warden"), seats);
        var ugin = (Planeswalker)game.Place(game.Alice, "Ugin, the Spirit Dragon");
        ugin.AddLoyalty(10);
        var ultimate = ugin.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == -10);
        game.Script(game.Alice).QueueChoice(offered => [.. offered.Where(c => ((ICard)c).Name == "Soul Warden")]);

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(ultimate, []))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Soul Warden").Should().Be(2);
        game.Alice.LifeTotal.Should().Be(29, "7 for Ugin and one for each Soul Warden seeing the other");
    }

    [Fact]
    public async Task BuriedAlive_PutsItsCardsIntoTheGraveyardTogether()
    {
        using var game = Table(Library("Grizzly Bears", "Elvish Mystic", "Goblin Piker"));
        var script = game.Script(game.Alice);
        string[] names = ["Grizzly Bears", "Elvish Mystic", "Goblin Piker"];
        foreach (var name in names) script.QueueLibraryPick(found => found.FirstOrDefault(c => c.Name == name));
        var moved = WatchFirst(game, ZoneType.Graveyard, names);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Buried Alive", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        moved().Should().Be(3);
    }

    [Fact]
    public async Task GoblinRingleader_PutsItsGoblinsIntoHandTogether()
    {
        using var game = Table(Library("Goblin Piker", "Raging Goblin", "Shock", "Forest"));
        var moved = WatchFirst(game, ZoneType.Hand, ["Goblin Piker", "Raging Goblin"]);

        await game.EnterAsync(game.Alice, "Goblin Ringleader");
        await game.ResolveAsync();

        moved().Should().Be(2);
    }

    [Fact]
    public async Task Stargaze_AsksWhichCardsToTake_AndMovesBothHalvesTogether()
    {
        using var game = Table(Library("Grizzly Bears", "Elvish Mystic", "Goblin Piker", "Raging Goblin"));
        var script = game.Script(game.Alice);
        script.QueueX(2);
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Goblin Piker"));
        script.QueueLibraryPick(found => found.Single(c => c.Name == "Raging Goblin"));
        var moved = WatchFirst(game, ZoneType.Graveyard, ["Grizzly Bears", "Elvish Mystic"]);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Stargaze", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain(["Goblin Piker", "Raging Goblin"]);
        moved().Should().Be(2);
    }

    [Theory]
    [InlineData("Brainstorm")]
    [InlineData("Jace, the Mind Sculptor")]
    public async Task TwoCardsFromHand_GoOnTopInTheChosenOrder(string card)
    {
        using var game = Table(Library("Shock", "Forest", "Island"));
        var script = game.Script(game.Alice);
        List<ICard>? chosen = null;
        script.QueueChoice(hand =>
        {
            chosen = [.. hand.Cast<ICard>().Where(c => c.Name is "Island" or "Shock").OrderBy(c => c.Name)];
            return [.. chosen.Cast<object>()];
        });

        if (card == "Brainstorm")
        {
            (await game.CastAsync(game.Alice, game.Place(game.Alice, card, ZoneType.Hand))).Should().BeTrue();
        }
        else
        {
            var jace = game.Place(game.Alice, card);
            var zero = jace.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 0);
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(zero, []))).Should().BeTrue();
        }
        await game.ResolveAsync();

        chosen.Should().NotBeNull($"{card} asks which two cards and their order");
        game.Alice.Zones.Library.GetCards().Take(2).Should().Equal(chosen!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JaceTheMindSculptor_MayBottomTheTopCard(bool bottom)
    {
        using var game = Table(Library("Shock", "Forest"));
        var jace = game.Place(game.Alice, "Jace, the Mind Sculptor");
        var plus = jace.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 2);
        var script = game.Script(game.Alice);
        script.OtherTargets = _ => [game.Alice];
        script.QueueYesNo(bottom);
        var top = game.Alice.Zones.Library.GetCards().First();

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(plus, []))).Should().BeTrue();
        await game.ResolveAsync();

        var library = game.Alice.Zones.Library.GetCards().ToList();
        (bottom ? library[^1] : library[0]).Should().BeSameAs(top);
    }

    [Theory]
    [InlineData("Buried Alive")]
    [InlineData("Stargaze")]
    public async Task RestInPeace_ExilesEachCardOfTheBatch(string card)
    {
        using var game = Table(Library("Grizzly Bears", "Elvish Mystic", "Goblin Piker", "Raging Goblin"));
        await game.EnterAsync(game.Alice, "Rest in Peace");
        await game.ResolveAsync();
        var script = game.Script(game.Alice);
        string[] names;
        if (card == "Buried Alive")
        {
            names = ["Grizzly Bears", "Elvish Mystic", "Goblin Piker"];
            foreach (var name in names) script.QueueLibraryPick(found => found.FirstOrDefault(c => c.Name == name));
        }
        else
        {
            names = ["Grizzly Bears", "Elvish Mystic"];
            script.QueueX(2);
            script.QueueLibraryPick(found => found.Single(c => c.Name == "Goblin Piker"));
            script.QueueLibraryPick(found => found.Single(c => c.Name == "Raging Goblin"));
        }

        (await game.CastAsync(game.Alice, game.Place(game.Alice, card, ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty("rule 614.1: each card is replaced on its own");
        game.Alice.Zones.Exile.GetCards().Select(c => c.Name).Should().Contain(names);
    }

    [Fact]
    public async Task SilundiVision_TheMayCanBeDeclined()
    {
        using var game = Table(Library("Shock", "Forest"));
        game.Script(game.Alice).QueueLibraryPick(_ => null);

        // The spell, not the land on its back.
        var vision = game.Place(game.Alice, "Silundi Vision", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(vision, [], MdfcBackFace: false))).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle("the player is asked");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Count().Should().Be(22);
    }
}
