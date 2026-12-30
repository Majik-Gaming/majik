using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the opponent-draws row: only an opponent may be chosen, and the chosen one draws (CR 102.2, 608.2b).</summary>
internal sealed class OpponentDrawsSpellGame : BoardSpellGame
{
    internal override string Row => "opponent-draws";
    internal override string Words => "target opponent draws two cards";
    internal override IEnumerable<string> OtherWords =>
        ["target opponent draws two card", "target player draws two cards", "each player draws two cards"];

    internal override bool TargetsAnOpponent(string words) => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var each = DrawnBoard.Printed(words) * casters.Count;
        // The named players are those of the card's caster, the first to resolve a spell.
        return DrawnBoard.Of(game, p => ReferenceEquals(p, foe) ? each : 0) with
        {
            Chosen = [foe], Named = [.. game.Players.Where(p => !ReferenceEquals(p, casters[0]))],
        };
    }
}
