using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class OwnEntryCountersThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Cindering Cutthroat", 1, OpponentWordings.AnOpponent, false)]
    [ThreeSeatCase("Cryptborn Horror", 2, OpponentWordings.AnOpponent, true)]
    [ThreeSeatCase("Frilled Sparkshooter", 2, OpponentWordings.AnOpponent, false)]
    [ThreeSeatCase("Mounted Dreadknight", 2, OpponentWordings.AnOpponent, false)]
    public async Task EntryReadsTheThirdSeatsLifeLossEvenAfterThatPlayerLeaves(string name, bool totalsLife)
    {
        using var game = new TestGame(carol: new());
        game.Alice.LoseLife(7);
        Assert.Equal(0, await EntryCounters());

        game.Carol.LoseLife(2);
        Assert.Equal(totalsLife ? 2 : 1, await EntryCounters());

        game.Game.Leave(game.Carol, LeaveReason.Conceded);
        Assert.Equal(totalsLife ? 2 : 1, await EntryCounters());

        game.Bob.LoseLife(3);
        Assert.Equal(totalsLife ? 5 : 1, await EntryCounters());

        async Task<int> EntryCounters()
        {
            var entrant = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(game.Alice, name));
            await game.ResolveAsync();
            return entrant.Counters.Count(CounterType.PlusOnePlusOne);
        }
    }
}
