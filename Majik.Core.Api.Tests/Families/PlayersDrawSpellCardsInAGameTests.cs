using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The whole cards whose spell says who draws (CR 115.1, 121.2c, 608.2h), each at two and at four seats.</summary>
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
}
