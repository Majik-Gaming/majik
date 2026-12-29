using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class DominatorDroneInAGameTests
{
    [Theory]
    [Validates("Dominator Drone", 3)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheDeckCardIsColorlessAndItsDrainAndIngestWork(int seats, bool hasAnotherColorlessCreature)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Deck: ["Dominator Drone", "Swamp"]), new(Deck: ["Forest", "Island"]),
            playersGame: true);
        var you = game.Alice;
        var attacked = game.Bob;
        var top = attacked.Zones.Library.GetCards().First();
        var drone = Assert.IsAssignableFrom<Creature>(you.Zones.Library.GetCards().First());
        Assert.Equal("Dominator Drone", drone.Name);

        // CR 702.114a: devoid makes it colorless even with a black mana cost.
        Assert.Empty(CardColors.GetColors(drone));
        game.Services.Zones.MoveCard(drone, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(you);
        if (hasAnotherColorlessCreature) game.Place(you, "Memnite");
        game.AddMana(you, "{2}{B}");
        Assert.True(await game.CastAsync(you, drone));
        await game.ResolveAsync();
        Assert.True(drone.IsPresentOnBattlefield);
        Assert.Empty(CardColors.GetColors(drone));

        // CR 603.4: the entry trigger checks for another colorless creature.
        var opponentLife = hasAnotherColorlessCreature ? 18 : 20;
        Assert.All(game.Players.Where(player => player != you), player => Assert.Equal(opponentLife, player.LifeTotal));
        Assert.Equal(20, you.LifeTotal);

        // CR 702.115a: only the player dealt combat damage exiles a card.
        game.Script(you).QueueAttackers(new CombatPlan([new(drone, attacked)]));
        await game.RunTurnAsync(you);
        Assert.Same(top, Assert.Single(attacked.Zones.Exile.GetCards()));
        Assert.All(game.Players.Where(player => player != attacked), player => Assert.Empty(player.Zones.Exile.GetCards()));
    }
}
