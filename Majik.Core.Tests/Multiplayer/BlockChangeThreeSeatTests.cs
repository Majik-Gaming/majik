using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class BlockChangeThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Abyssal Nightstalker", 1, OpponentWordings.DefendingPlayer, true, 0)]
    [ThreeSeatCase("Alley Grifters", 1, OpponentWordings.DefendingPlayer, false, 0)]
    [ThreeSeatCase("Corrupt Official", 2, OpponentWordings.DefendingPlayer, false, 0)]
    [ThreeSeatCase("Slate Street Ruffian", 1, OpponentWordings.DefendingPlayer, false, 0)]
    [ThreeSeatCase("Flint Golem", 1, OpponentWordings.DefendingPlayer, false, 3)]
    public async Task TheBlockInstructionChangesOnlyTheDefendingSeat(string name, bool unblocked, int mill)
    {
        string[] library = ["Forest", "Island", "Swamp", "Mountain", "Plains"];
        using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: library), carol: new(Deck: library));
        var source = (Permanent)game.Place(game.Alice, name);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var secondHand = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var thirdHand = game.Place(game.Carol, "Forest", ZoneType.Hand);
        var libraryCount = game.Carol.Zones.Library.CardsView.Count;
        source.ClearSummoningSickness();
        other.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Carol), new(other, game.Bob)]));
        if (!unblocked) game.Script(game.Carol).QueueBlockers(new BlockPlan([new(blocker, source)]));
        if (mill == 0 && name != "Corrupt Official") game.Script(game.Carol).QueueChoice(_ => [thirdHand]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Hand, secondHand.Zone);
        Assert.Equal(mill == 0 ? ZoneType.Graveyard : ZoneType.Hand, thirdHand.Zone);
        Assert.Equal(libraryCount, game.Bob.Zones.Library.CardsView.Count);
        Assert.Equal(libraryCount - mill, game.Carol.Zones.Library.CardsView.Count);
    }
}
