using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the target-draws row: any player may be chosen, and the chosen one draws for each spell that
/// resolves (CR 115.1a, 121.2).</summary>
internal sealed class TargetDrawsSpellGame : BoardSpellGame
{
    private static readonly string[] Numbers = ["", "a", "two", "three", "four", "five", "six", "seven"];

    internal override string Row => "target-draws";
    internal override string Words => "target player draws two cards";
    internal override IEnumerable<string> OtherWords =>
        ["target opponent draws two cards", "each player draws two cards", "target player draws two card"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var word = words.Split(' ')[3];
        // "X cards": the fixture and the pool cards announce three.
        var each = word == "X" ? 3 : Array.IndexOf(Numbers, word);
        string Now(Player p) => $"{p.Zones.Hand.GetCards().Count()}/{p.Zones.Library.GetCards().Count()}";
        var expected = string.Join(" ", game.Players.Select(p => ReferenceEquals(p, foe)
            ? $"{p.Zones.Hand.GetCards().Count() + each * casters.Count}/{p.Zones.Library.GetCards().Count() - each * casters.Count}"
            : Now(p)));
        return new(() => string.Join(" ", game.Players.Select(Now)), expected)
        {
            Chosen = [foe], Named = [.. game.Players],
        };
    }
}
