using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the you-and-opponent-draw row: the controller of each spell and the chosen opponent draw (CR 121.2c, 608.2b).</summary>
internal sealed class YouAndOpponentDrawSpellGame : BoardSpellGame
{
    internal override string Row => "you-and-opponent-draw";
    internal override string Words => "you and target opponent each draw three cards";
    internal override IEnumerable<string> OtherWords =>
        ["you and target opponent each draw three card", "you and target player each draw three cards", "target opponent draws three cards"];

    internal override bool TargetsAnOpponent(string words) => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var each = DrawnBoard.Printed(words);
        return DrawnBoard.Of(game, p => each * (ReferenceEquals(p, foe) ? casters.Count : casters.Count(c => ReferenceEquals(c, p))))
            with { Chosen = [foe], Named = [.. game.Players.Where(p => !ReferenceEquals(p, casters[0]))] };
    }
}
