using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the end-turn row: as the spell resolves the turn begins to end and the resolving card is exiled,
/// not put into a graveyard (CR 725.1b). The skip itself and what waits on the stack are played by
/// <see cref="TimeStopInAGameTests"/>.</summary>
internal sealed class EndTurnSpellGame : BoardSpellGame
{
    internal override string Row => "end-turn";
    internal override string Words => "end the turn";
    internal override IEnumerable<string> OtherWords => ["end the combat phase", "you may end the turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        new(() => $"{game.Game.PeriodEnding} {game.Players.Sum(p => p.Zones.Exile.Count)}", "Turn 1");
}
