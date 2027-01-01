using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ResolvingBaseSizeThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Flatline", 1, OpponentWordings.AnOpponent)]
    public async Task FlatlineSetsBothOpponentsCreatures()
    {
        using var game = new TestGame(carol: new());
        var ally = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Alice, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Ancient Brontodon");
        var spell = game.Place(game.Carol, "Flatline", ZoneType.Hand);
        game.SetTurn(game.Carol);
        game.AddMana(game.Carol, "CCU");

        Assert.True(await game.CastAsync(game.Carol, spell));
        await game.ResolveAsync();

        Assert.Equal((2, 2), (ally.GetEffectivePower(), ally.GetEffectiveToughness()));
        Assert.Equal((0, 1), (first.GetEffectivePower(), first.GetEffectiveToughness()));
        Assert.Equal((0, 1), (second.GetEffectivePower(), second.GetEffectiveToughness()));
    }
}
