using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>The spells that say who draws, at a table of three (CR 102.2, 121.2c). The third seat is the chosen opponent, the
/// one a "you and the opponent" shortcut misses.</summary>
public class ThreeSeatDrawSpellTests
{
    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;
    private Player[] Everyone => [Alice, Bob, Carol];

    private async Task CastAsync(string name, params object[] targets)
    {
        foreach (var player in Everyone)
            for (var i = 0; i < 4; i++) _game.Place(player, "Island", ZoneType.Library);
        _game.AddMana(Alice, "UUWWGGGG");
        var spell = _game.Place(Alice, name, ZoneType.Hand);
        (await _game.CastAsync(Alice, spell, targets)).Should().BeTrue($"{name} is cast");
        await _game.ResolveAsync();
    }

    private int[] Hands() => [.. Everyone.Select(p => p.Zones.Hand.GetCards().Count())];

    [Fact]
    [ThreeSeatProof("Prosperity", 1, OpponentWordings.EachPlayer)]
    public async Task Prosperity_EachPlayerDrawsX()
    {
        _game.Script(Alice).QueueX(2);

        await CastAsync("Prosperity");

        Hands().Should().Equal(2, 2, 2);
    }

    [Fact]
    [ThreeSeatProof("Nature's Resurgence", 1, OpponentWordings.EachPlayer)]
    public async Task NaturesResurgence_EachPlayerCountsTheirOwnGraveyard()
    {
        for (var i = 0; i < 2; i++) _game.Place(Bob, "Grizzly Bears", ZoneType.Graveyard);
        _game.Place(Carol, "Grizzly Bears", ZoneType.Graveyard);

        await CastAsync("Nature's Resurgence");

        Hands().Should().Equal(0, 2, 1);
    }

    [Fact]
    [ThreeSeatProof("Bargain", 1, OpponentWordings.TargetOpponent)]
    public async Task Bargain_TheThirdSeatMayBeTheOpponent()
    {
        await CastAsync("Bargain", Carol);

        Hands().Should().Equal(0, 0, 1);
    }

    [Fact]
    [ThreeSeatProof("Secret Rendezvous", 1, OpponentWordings.TargetOpponent)]
    public async Task SecretRendezvous_YouAndTheThirdSeatDraw()
    {
        await CastAsync("Secret Rendezvous", Carol);

        Hands().Should().Equal(3, 0, 3);
    }
}
