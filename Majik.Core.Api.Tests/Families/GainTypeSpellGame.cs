using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the gain-type row: only the target becomes an artifact and it stays what it was
/// (CR 205.1b, 613.1d).</summary>
internal sealed class GainTypeSpellGame : BoardSpellGame
{
    internal override string Row => "gain-type";
    internal override string Words => "target permanent becomes an artifact in addition to its other types until end of turn";
    internal override IEnumerable<string> OtherWords =>
        ["permanents you control become artifacts in addition to their other types until end of turn",
            "target permanent becomes an artifact until end of turn",
            "target permanent becomes a creature in addition to its other types until end of turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var creature = Put(game, casters[0], "Grizzly Bears");
        var other = Put(game, casters[0], "Hill Giant");
        var theirs = Put(game, foe, "Elite Vanguard");
        Card[] all = [creature, other, theirs];
        string Seen(Func<Card, bool> artifact) =>
            string.Join(" ", all.Select(c => $"{c.Name}:{artifact(c)}:{CurrentCharacteristics.HasType(c, CardType.Creature)}"));
        return new(
            () => Seen(c => CurrentCharacteristics.HasType(c, CardType.Artifact)),
            string.Join(" ", all.Select(c => $"{c.Name}:{c == creature}:True")))
        {
            Chosen = [creature],
            Named = [.. all],
        };
    }
}
