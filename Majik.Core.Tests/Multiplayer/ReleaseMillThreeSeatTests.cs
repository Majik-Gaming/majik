using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ReleaseMillThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Worry Beads", 1, OpponentWordings.EachPlayer)]
    public async Task EachUpkeepMillsOnlyTheActivePlayer()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Worry Beads");
        var last = game.Players.ToDictionary(player => player, player => game.Place(player, "Island", ZoneType.Library));
        var milled = new HashSet<Player>();
        foreach (var active in game.Players)
        {
            game.SetTurn(active, StepStateType.Untap, turn: milled.Count + 2);
            await game.BeginStepAsync(StepStateType.Upkeep);
            await game.ResolveAsync();
            milled.Add(active);
            foreach (var (player, card) in last)
            {
                Assert.Equal(milled.Contains(player) ? ZoneType.Graveyard : ZoneType.Library, card.Zone);
                Assert.False(player.HasLost);
            }
        }
    }

    [Fact]
    [ThreeSeatProof("Relic Golem", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Merfolk Windrobber", 3, OpponentWordings.AnOpponent)]
    public async Task TheEightCardsMustBeInOneOpponentsGraveyard()
    {
        foreach (var otherSeat in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var you = game.Alice;
            var foe = otherSeat ? game.Carol : game.Bob;
            var threat = (Permanent)game.Place(foe, "Grizzly Bears");
            var golem = (Permanent)game.Place(you, "Relic Golem");
            var windrobber = (Permanent)game.Place(you, "Merfolk Windrobber");
            var draw = Assert.Single(windrobber.Abilities.OfType<ActivatedAbility>());
            var top = game.Place(you, "Island", ZoneType.Library);
            game.SetTurn(you);
            golem.ClearSummoningSickness();
            foreach (var player in game.Players)
                for (var i = 0; i < (player == you ? 8 : 7); i++) game.Place(player, "Forest", ZoneType.Graveyard);

            Assert.False(BlockLegality.CanAttack(golem, out _, game.Services.Effects));
            Assert.False(BlockLegality.CanBlock(golem, threat, game.Services.Effects));
            Assert.False(await game.ActivateAsync(you, draw));
            Assert.True(windrobber.IsPresentOnBattlefield);
            game.Place(foe, "Forest", ZoneType.Graveyard);
            Assert.True(BlockLegality.CanAttack(golem, out _, game.Services.Effects));
            Assert.True(BlockLegality.CanBlock(golem, threat, game.Services.Effects));
            Assert.True(await game.ActivateAsync(you, draw));
            Assert.Equal(ZoneType.Graveyard, windrobber.Zone);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Hand, top.Zone);
        }
    }
}
