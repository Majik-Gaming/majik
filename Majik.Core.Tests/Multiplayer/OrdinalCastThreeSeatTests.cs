using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

[Trait("NotAGuard", "plays the named cast triggers with three players")]
public sealed class OrdinalCastThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Howling Moon", 2, OpponentWordings.AnOpponent, CardSubtype.Wolf)]
    [ThreeSeatCase("Kraum, Ludevic's Opus", 2, OpponentWordings.AnOpponent, (object)null!)]
    [ThreeSeatCase("Monologue Tax", 1, OpponentWordings.AnOpponent, CardSubtype.Treasure)]
    public async Task EachOpponentHasTheirOwnOrdinal(string name, CardSubtype? tokenSubtype)
    {
        using var game = Table();
        var you = game.Alice;
        game.Place(you, name);
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);

        await CastFog(game, you);
        await CastFog(game, you);
        var foes = game.Players.Skip(1).ToArray();
        foreach (var foe in foes) await CastFog(game, foe);
        Tokens().Should().Be(0);
        you.Zones.Hand.Count.Should().Be(0);

        for (var n = 1; n <= foes.Length; n++)
        {
            await CastFog(game, foes[n - 1]);
            Tokens().Should().Be(tokenSubtype is null ? 0 : n);
            you.Zones.Hand.Count.Should().Be(tokenSubtype is null ? n : 0);
        }

        int Tokens() => tokenSubtype is { } subtype
            ? you.Zones.Battlefield.CardsView.Count(card => card is Permanent { IsToken: true } && card.HasSubtype(subtype))
            : 0;
    }

    [Fact]
    [ThreeSeatProof("Devoted Duelist", 2, OpponentWordings.EachOpponent)]
    public async Task TheControllersSecondSpellDamagesBothOpponents()
    {
        using var game = Table();
        game.Place(game.Alice, "Devoted Duelist");
        await CastFog(game, game.Bob);
        await CastFog(game, game.Bob);
        await CastFog(game, game.Alice);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20);
        await CastFog(game, game.Alice);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19, 19);
    }

    [Fact]
    [ThreeSeatProof("Hearthborn Battler", 2, OpponentWordings.TargetOpponent)]
    public async Task TheAnyPlayerTriggerCanAimAtAnOpponentOtherThanTheCaster()
    {
        using var game = Table();
        var other = game.Players[^1];
        game.Place(game.Alice, "Hearthborn Battler");
        await CastFog(game, game.Bob);
        await CastFog(game, other);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 20);
        game.Script(game.Alice).QueueTargets([other]);
        await CastFog(game, game.Bob);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 18);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await CastFog(game, other);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 18, 18);
    }

    [Fact]
    [ThreeSeatProof("Wayspeaker Bodyguard", 2, OpponentWordings.AnOpponent)]
    public async Task TheControllerChoosesAnOpposingCreatureToTap()
    {
        using var game = Table();
        game.Place(game.Alice, "Wayspeaker Bodyguard");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var chosen = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        await CastFog(game, game.Alice);
        chosen.IsTapped.Should().BeFalse();
        game.Script(game.Alice).QueueTargets([chosen]);
        await CastFog(game, game.Alice);
        first.IsTapped.Should().BeFalse();
        chosen.IsTapped.Should().BeTrue();
    }

    private static TestGame Table()
    {
        var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        return game;
    }

    private static async Task CastFog(TestGame game, Player caster)
    {
        var fog = game.Place(caster, "Fog", ZoneType.Hand);
        game.AddMana(caster, "G");
        Assert.True(await game.CastAsync(caster, fog));
        await game.ResolveAsync();
    }
}
