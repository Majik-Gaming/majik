using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Game;

public sealed class TurnDeathCountTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void ReversingAnActionRestoresBothDeathCounts()
    {
        var turn = new TurnState();
        turn.RecordCreatureLeftBattlefield(_game.Alice, died: true, token: true);
        turn.RecordCreatureDied(_game.Bob);
        var reverse = turn.RememberForReversal();

        turn.RecordCreatureDied(_game.Alice);
        turn.RecordCreatureLeftBattlefield(_game.Bob, died: true, token: true);
        turn.RecordCreatureLeftBattlefield(_game.Alice, died: false, token: false);
        Assert.Equal(4, turn.CreaturesDiedThisTurn);
        Assert.Equal(2, turn.NontokenCreaturesDiedThisTurn);

        reverse();

        Assert.Equal(2, turn.CreaturesDiedThisTurn);
        Assert.Equal(1, turn.NontokenCreaturesDiedThisTurn);
    }
}
