using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the chosen-protection row: the controller of the spell or of its copy names red as it resolves,
/// and only the target is protected from it (CR 608.2d, 702.16a).</summary>
internal sealed class ChosenProtectionSpellGame : BoardSpellGame
{
    internal override string Row => "chosen-protection";
    internal override string Words => "target creature gains protection from the color of your choice until end of turn";
    internal override IEnumerable<string> OtherWords =>
        ["creatures you control gain protection from the color of your choice until end of turn",
            "target creature gains protection from the card type of your choice until end of turn",
            "this creature gains protection from the color of your choice until end of turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var creature = Put(game, casters[0], "Grizzly Bears");
        var other = Put(game, casters[0], "Hill Giant");
        var theirs = Put(game, foe, "Elite Vanguard");
        Card[] all = [creature, other, theirs];
        foreach (var caster in casters) InstructionGame.QueueColor(game, caster);
        string Seen(Func<Card, bool> protects) => string.Join(" ", all.Select(c => $"{c.Name}:{protects(c)}"));
        return new(
            () => Seen(c => Protection.HasProtectionFromColor(c, ManaColor.Red)),
            Seen(c => c == creature))
        {
            Chosen = [creature],
            Named = words.Contains(" you control ", StringComparison.Ordinal) ? [creature, other] : [.. all],
        };
    }
}
