using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the animate-permanent row: only the target land becomes a creature, of the size the words say,
/// and it is still a land (CR 205.1b, 613.1d, 613.4b).</summary>
internal sealed class AnimatePermanentSpellGame : BoardSpellGame
{
    internal override string Row => "animate-permanent";
    internal override string Words => "target land becomes a 3/3 Elemental creature with haste until end of turn. It's still a land";
    internal override IEnumerable<string> OtherWords =>
        ["all lands you control become 3/3 Elemental creatures until end of turn. They're still lands",
            "target creature becomes a 3/3 Elemental creature until end of turn. It's still a land",
            "target land becomes a 3/3 Elemental creature. It's still a land"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var land = (Permanent)Put(game, casters[0], "Forest");
        var other = (Permanent)Put(game, casters[0], "Mountain");
        var theirs = (Permanent)Put(game, foe, "Island");
        Permanent[] all = [land, other, theirs];
        string Seen() => string.Join(" ", all.Select(p =>
            $"{p.Name}:{CurrentCharacteristics.HasType(p, CardType.Creature)}:{CurrentCharacteristics.HasType(p, CardType.Land)}"
            + (CurrentCharacteristics.HasType(p, CardType.Creature) ? $":{p.GetEffectivePower()}/{p.GetEffectiveToughness()}" : "")));
        return new(Seen, "Forest:True:True:3/3 Mountain:False:True Island:False:True")
        {
            Chosen = [land],
            Named = words.Contains(" you control ", StringComparison.Ordinal) ? [land, other] : [.. all],
        };
    }
}
