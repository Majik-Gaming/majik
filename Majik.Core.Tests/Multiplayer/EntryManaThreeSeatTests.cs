using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class EntryManaThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Famished Foragers", 1, OpponentWordings.AnOpponent, 3, ManaColor.Red)]
    [ThreeSeatCase("Flamecache Gecko", 1, OpponentWordings.AnOpponent, 2, ManaColor.Black)]
    public async Task EntryAddsManaOnceTheThirdSeatAloneLostLife(string name, int amount, ManaColor first)
    {
        using var game = new TestGame(carol: new());
        game.Alice.LoseLife(7);
        await Enter();
        Assert.Equal(0, game.Alice.ManaPool.Total);

        game.Carol.LoseLife(2);
        game.Game.Leave(game.Carol, LeaveReason.Conceded);
        await Enter();

        Assert.Equal(amount, game.Alice.ManaPool.Total);
        Assert.Contains(game.Alice.ManaPool.Units, unit => unit.Color == first);
        Assert.Equal(0, game.Bob.ManaPool.Total);

        async Task Enter()
        {
            await game.EnterAsync(game.Alice, name);
            await game.ResolveAsync();
        }
    }
}
