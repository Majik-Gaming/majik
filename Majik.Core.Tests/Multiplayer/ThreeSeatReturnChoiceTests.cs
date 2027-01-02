using Majik.Core.CardData;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatReturnChoiceTests
{
    private const OpponentWordings Each = OpponentWordings.EachPlayer;

    [Fact]
    [ThreeSeatProof("Curfew", 1, Each)]
    public async Task CurfewReturnsEachPlayersCreature()
    {
        using var game = new TestGame(carol: new());
        var creatures = game.Players.Select(player => game.Place(player, "Grizzly Bears")).ToArray();
        var curfew = game.Place(game.Alice, "Curfew", ZoneType.Hand);
        game.SetTurn(game.Carol);
        game.AddMana(game.Alice, "U");

        Assert.True(await game.CastAsync(game.Alice, curfew));
        await game.ResolveAsync();

        Assert.All(creatures, card => Assert.Contains(card, card.Owner!.Zones.Hand.CardsView));
    }

    [Theory]
    [ThreeSeatCase("Sunken Hope", 1, Each)]
    [ThreeSeatCase("Blood Clock", 1, Each)]
    [ThreeSeatCase("Umbilicus", 1, Each)]
    public async Task TheReturnAppliesOnlyToThePlayerWhoseUpkeepItIs(string name)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        var creatures = game.Players.Select(player => game.Place(player, "Grizzly Bears")).ToArray();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            var creature = creatures[i];
            game.SetTurn(player, StepStateType.Untap, i + 1);
            game.Script(player).QueueYesNo(false);
            // When Alice controls the source she must return her creature instead of the source.
            game.Script(player).QueueChoice(options => [Assert.Single(options, candidate => ReferenceEquals(candidate, creature))]);
            await game.BeginStepAsync(StepStateType.Upkeep);
            Assert.Equal(ZoneType.Hand, creature.Zone);
            Assert.All(creatures.Skip(i + 1), card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        }
    }
}
