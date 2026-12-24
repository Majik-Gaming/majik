using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The whole cards whose spell says who draws (CR 115.1, 121.2c, 608.2h), each at two and at four seats.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("a target that gains hexproof, and a limit of one draw a turn")]
public sealed class PlayersDrawSpellCardsInAGameTests
{
    private const string Mana = "UUUUWWWWGGGG";

    private static TestGame Seated(int seats)
    {
        var game = seats == 4 ? new TestGame(carol: new(), dave: new()) : new TestGame();
        foreach (var player in game.Players)
            for (var i = 0; i < 9; i++) game.Place(player, "Island", ZoneType.Library);
        return game;
    }

    private static Card InHand(TestGame game, string name)
    {
        game.AddMana(game.Alice, Mana);
        game.SetTurn(game.Alice);
        return game.Place(game.Alice, name, ZoneType.Hand);
    }

    private static int Held(Player player) => player.Zones.Hand.GetCards().Count();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Prosperity_EachPlayerDrawsX(int seats)
    {
        using var game = Seated(seats);
        var spell = InHand(game, "Prosperity");
        game.Script(game.Alice).QueueX(3);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(Held).Should().AllBeEquivalentTo(3);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Bargain_TheOpponentDrawsAndTheCasterGainsSeven(int seats)
    {
        using var game = Seated(seats);
        var foe = game.Players[^1];
        var life = game.Alice.LifeTotal;
        var spell = InHand(game, "Bargain");

        (await game.CastAsync(game.Alice, spell, foe)).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(Held).Should().Equal(game.Players.Select(p => ReferenceEquals(p, foe) ? 1 : 0));
        game.Alice.LifeTotal.Should().Be(life + 7);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task Bargain_TheCasterIsNoOpponent()
    {
        using var game = Seated(2);
        var spell = InHand(game, "Bargain");

        (await game.CastAsync(game.Alice, spell, game.Alice)).Should().BeFalse();

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SecretRendezvous_YouAndTheOpponentEachDrawThree(int seats)
    {
        using var game = Seated(seats);
        var foe = game.Players[^1];
        var drawn = game.Record<CardDrawnEvent>();
        var spell = InHand(game, "Secret Rendezvous");

        (await game.CastAsync(game.Alice, spell, foe)).Should().BeTrue($"{Majik.Core.CardData.CardImplementation.RefusalOf(spell)?.Reason}");
        await game.ResolveAsync();

        // Alice is active, so she draws first (CR 121.2c).
        drawn.Select(e => e.Player.Name).Should().Equal(
            [.. Enumerable.Repeat(game.Alice.Name, 3), .. Enumerable.Repeat(foe.Name, 3)]);
    }

    /// <summary>CR 608.2b — the only target has left, so "you" draw nothing either.</summary>
    [Fact]
    public async Task SecretRendezvous_WithItsTargetGoneNobodyDraws()
    {
        using var game = Seated(4);
        var drawn = game.Record<CardDrawnEvent>();
        var spell = InHand(game, "Secret Rendezvous");

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        game.Game.Leave(game.Bob, Majik.Core.Game.LeaveReason.Conceded);
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NaturesResurgence_EachPlayerCountsTheirOwnGraveyard(int seats)
    {
        using var game = Seated(seats);
        for (var seat = 0; seat < seats; seat++)
        {
            for (var i = 0; i <= seat; i++) game.Place(game.Players[seat], "Grizzly Bears", ZoneType.Graveyard);
            game.Place(game.Players[seat], "Island", ZoneType.Graveyard);
        }
        var spell = InHand(game, "Nature's Resurgence");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(Held).Should().Equal(Enumerable.Range(1, seats));
    }

    /// <summary>CR 608.2b, 702.11b — the only target has hexproof as the spell resolves: "you" draw nothing, and Bargain's
    /// other paragraph gains no life.</summary>
    [Theory]
    [InlineData("Secret Rendezvous", 2)]
    [InlineData("Secret Rendezvous", 4)]
    [InlineData("Bargain", 2)]
    [InlineData("Bargain", 4)]
    public async Task ATargetThatGainsHexproof_StopsTheWholeSpell(string name, int seats)
    {
        using var game = Seated(seats);
        var life = game.Alice.LifeTotal;
        var spell = InHand(game, name);

        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        game.Place(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        game.Players.Select(Held).Should().AllBeEquivalentTo(0);
        game.Alice.LifeTotal.Should().Be(life);
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 707.10c — the copy's controller and its new target draw, the original's controller and target too.</summary>
    [Fact]
    public async Task SecretRendezvous_ACopyWithANewTargetDrawsForBothPairs()
    {
        using var game = Seated(4);
        var spell = InHand(game, "Secret Rendezvous");
        (await game.CastAsync(game.Alice, spell, game.Bob)).Should().BeTrue();
        game.AddMana(game.Carol, "UU");
        var twincast = game.Place(game.Carol, "Twincast", ZoneType.Hand);

        (await game.CastAsync(game.Carol, twincast, game.Services.Stack.GetAll().Single())).Should().BeTrue();
        game.Script(game.Carol).QueueTargets([game.Players[3]]);
        await game.ResolveAsync();

        game.Players.Select(Held).Should().Equal(3, 3, 3, 3);
    }

    /// <summary>CR 121.6b, 702.52a — the target replaces its own first draw; the caster's draws are untouched.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SecretRendezvous_TheTargetMayDredge(int seats)
    {
        using var game = Seated(seats);
        var foe = game.Players[^1];
        var imp = game.Place(foe, "Stinkweed Imp", ZoneType.Graveyard);
        game.Script(foe).QueueYesNo(true);
        var spell = InHand(game, "Secret Rendezvous");

        (await game.CastAsync(game.Alice, spell, foe)).Should().BeTrue();
        await game.ResolveAsync();

        imp.Zone.Should().Be(ZoneType.Hand);
        (Held(game.Alice), Held(foe), foe.Zones.Library.Count).Should().Be((3, 3, 9 - 5 - 2));
    }

    /// <summary>CR 101.2, 121.2b — "can't draw more than one card each turn" stops each player's later draws only.</summary>
    [Theory]
    [InlineData("Prosperity", "Spirit of the Labyrinth", 1, 1, 1, 1)]
    [InlineData("Prosperity", "Narset, Parter of Veils", 1, 3, 1, 1)]
    [InlineData("Secret Rendezvous", "Spirit of the Labyrinth", 1, 0, 1, 0)]
    [InlineData("Nature's Resurgence", "Narset, Parter of Veils", 1, 2, 1, 1)]
    public async Task ALimitOfOneDrawATurn_HoldsForEachPlayer(string name, string limit, params int[] held)
    {
        using var game = Seated(4);
        foreach (var player in game.Players)
            for (var i = 0; i < 2; i++) game.Place(player, "Grizzly Bears", ZoneType.Graveyard);
        await game.EnterAsync(game.Bob, limit);
        var spell = InHand(game, name);
        game.Script(game.Alice).QueueX(3);

        (await game.CastAsync(game.Alice, spell, name == "Secret Rendezvous" ? [game.Carol] : [])).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(Held).Should().Equal(held);
    }

    /// <summary>CR 608.2h — every player's number is fixed before the first card is drawn: a creature card that reaches the
    /// last seat's graveyard while the caster draws adds nothing.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NaturesResurgence_CountsEveryGraveyardBeforeAnyoneDraws(int seats)
    {
        using var game = Seated(seats);
        foreach (var player in game.Players) game.Place(player, "Grizzly Bears", ZoneType.Graveyard);
        var spell = InHand(game, "Nature's Resurgence");
        var late = 0;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (!ReferenceEquals(e.Player, game.Alice)) return;
            game.Place(game.Players[^1], "Grizzly Bears", ZoneType.Graveyard);
            late++;
        });

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        late.Should().Be(1);
        game.Players.Select(Held).Should().AllBeEquivalentTo(1);
    }

    /// <summary>CR 704.3, 704.5b, 104.4a — everyone finishes their draws, then all who ran out lose at once: the stocked
    /// player wins, and with nobody stocked nobody does.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task Prosperity_PlayersWhoRunOutLoseTogether(int seats, bool lastIsStocked)
    {
        using var game = Seated(seats);
        foreach (var player in lastIsStocked ? game.Players.SkipLast(1) : game.Players)
            while (player.Zones.Library.Count > 1) game.Services.Zones.MoveCard(
                player.Zones.Library.GetCards().First(), ZoneType.Library, ZoneType.Exile, player);
        var stillIn = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => stillIn.Add(game.Players.Count(p => !p.HasLost)));
        var spell = InHand(game, "Prosperity");
        game.Script(game.Alice).QueueX(3);

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        stillIn.Should().HaveCount(lastIsStocked ? seats - 1 + 3 : seats).And.OnlyContain(count => count == seats);
        game.Players.Count(p => !p.HasLost).Should().Be(lastIsStocked ? 1 : 0);
        game.Game.Standing.Winner.Should().BeSameAs(lastIsStocked ? game.Players[^1] : null);
    }
}
