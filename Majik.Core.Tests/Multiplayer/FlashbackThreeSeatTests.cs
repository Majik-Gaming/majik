using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>The lines of the flashback sorceries that name each player, at three seats (CR 101.4, 120.3a, 701.17a).</summary>
public sealed class FlashbackThreeSeatTests
{
    private static TestGame Game() => new(new TestSeat(), new TestSeat(), new TestSeat());

    [Fact]
    [ThreeSeatProof("Chill of Foreboding", 1, OpponentWordings.EachPlayer)]
    public async Task ChillOfForeboding_EachOfTheThreeMillsFive()
    {
        using var game = Game();
        foreach (var player in game.Players)
            for (var i = 0; i < 7; i++) game.Place(player, "Island", ZoneType.Library);

        await Cast(game, "Chill of Foreboding", "{2}{U}");

        foreach (var player in game.Players) player.Zones.Library.GetCards().Should().HaveCount(2);
    }

    [Fact]
    [ThreeSeatProof("Howling Gale", 1, OpponentWordings.EachPlayer)]
    public async Task HowlingGale_DamagesEachOfTheThree() => await EachTakesOne("Howling Gale", "{1}{G}");

    [Fact]
    [ThreeSeatProof("Volcanic Spray", 1, OpponentWordings.EachPlayer)]
    public async Task VolcanicSpray_DamagesEachOfTheThree() => await EachTakesOne("Volcanic Spray", "{1}{R}");

    private static async Task EachTakesOne(string name, string mana)
    {
        using var game = Game();
        var lives = game.Players.ToDictionary(player => player, player => player.LifeTotal);

        await Cast(game, name, mana);

        game.Players.Should().HaveCount(3);
        foreach (var player in game.Players) player.LifeTotal.Should().Be(lives[player] - 1);
    }

    private static async Task Cast(TestGame game, string name, string mana)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
    }
}
