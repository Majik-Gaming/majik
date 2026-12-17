using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>
/// The one construction of a "{T}: Add one mana of …" line whose set is read from the game
/// (<see cref="ManaOutputSet"/>): one mana ability for each type the set may hold, in WUBRG
/// then C order, usable only while the set holds that type (CR 605.1a, 106.5, 106.7). The
/// set is read for whoever controls the permanent now.
/// </summary>
internal static class OutputSetMana
{
    public static void AddTo(Permanent permanent, Player owner, ManaOutputSet set)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(set);
        foreach (var ability in Abilities(permanent, owner, set)) permanent.AddAbility(ability);
    }

    /// <summary>The same abilities, for a caller that hands them out itself.</summary>
    internal static IEnumerable<ManaAbility> Abilities(Permanent permanent, Player owner, ManaOutputSet set) =>
        (set is ManaOutputSet.CouldProduce { ColorsOnly: false } ? "WUBRGC" : "WUBRG")
            .Select(letter => Build(permanent, owner, set, letter));

    private static ManaAbility Build(Permanent permanent, Player owner, ManaOutputSet set, char letter)
    {
        var mana = ManaCost.Parse(letter.ToString());
        return new ManaAbility(permanent, owner, mana, set switch
        {
            ManaOutputSet.CommanderIdentity => InIdentity(permanent, owner, ColorSets.OfLetter(letter)),
            ManaOutputSet.CouldProduce could => ManaRead.CouldProduce(permanent, owner, could.Lands, ManaCouldProduce.TypesOf(mana)),
            _ => throw new ArgumentOutOfRangeException(nameof(set), set, "Unknown mana output set."),
        })
        {
            ConditionIsOutput = true,
            Reflects = set as ManaOutputSet.CouldProduce,
            RebuildFor = (copy, you) => Build(copy, you, set, letter),
        };
    }

    // CR 903.4 — the color identity of the controller's commanders, fixed for the game.
    private static Func<bool> InIdentity(Permanent permanent, Player owner, ColorSet color) =>
        ManaRead.FixedChoice(() => (CommanderIdentityMana.IdentityOf(permanent.Controller ?? owner) & color) != 0);
}
