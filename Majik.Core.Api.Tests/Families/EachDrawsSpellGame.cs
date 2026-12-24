using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the each-draws row: every seat draws for each spell that resolves (CR 121.2c).</summary>
internal sealed class EachDrawsSpellGame : BoardSpellGame
{
    internal override string Row => "each-draws";
    internal override string Words => "each player draws two cards";
    internal override IEnumerable<string> OtherWords =>
        ["each player draws two card", "target player draws two cards", "each opponent draws two cards"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        // "X cards": the fixture and the pool cards announce three.
        var each = words.EndsWith(" X cards", StringComparison.Ordinal) ? 3 : DrawnBoard.Printed(words);
        return DrawnBoard.Of(game, _ => each * casters.Count);
    }
}
