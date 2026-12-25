using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

// CR 102.2, 115.1c. An opponent can be either of the two other players.
public sealed class OpposingCreaturesThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Sanctuary Lockdown", 2, OpponentWordings.AnOpponent)]
    public Task TapHumansToTapAnOpposingCreature() => TapAnOpposingCreature("Sanctuary Lockdown");

    [Fact]
    [ThreeSeatProof("Wanderbrine Trapper", 1, OpponentWordings.AnOpponent)]
    public Task TapAnotherCreatureToTapAnOpposingCreature() => TapAnOpposingCreature("Wanderbrine Trapper");

    private static async Task TapAnOpposingCreature(string name)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.Place(game.Alice, "Elite Vanguard");
        game.Place(game.Alice, "Elite Vanguard");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), carols)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new object[] { bobs, carols });
        carols.IsTapped.Should().BeTrue();
        bobs.IsTapped.Should().BeFalse();
    }

    [Fact]
    [ThreeSeatProof("Elesh Norn, Grand Cenobite", 3, OpponentWordings.AnOpponent)]
    public void BothOpponentsCreaturesShrinkWhileYourOtherCreaturesGrow()
    {
        using var game = new TestGame(carol: new());
        var giants = game.Players.Select(p => (Permanent)game.Place(p, "Hill Giant")).ToArray();
        var source = (Permanent)game.Place(game.Alice, "Elesh Norn, Grand Cenobite");

        Size(giants[0]).Should().Be((5, 5));
        giants.Skip(1).Select(Size).Should().Equal((1, 1), (1, 1));
        game.Leave(source, ZoneType.Graveyard);
        giants.Select(Size).Should().Equal((3, 3), (3, 3), (3, 3));
    }

    private static (int, int) Size(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
