using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>
/// The one construction of a "{T}: Add one mana of …" line whose set is read from the game
/// (<see cref="ManaOutputSet"/>): one mana ability for each type the set may hold, in WUBRG
/// then C order, usable only while the set holds that type (CR 605.1a, 106.5, 106.7), and one
/// that adds no mana, usable only while the set is empty (CR 605.2). The set is read for
/// whoever controls the permanent now.
/// </summary>
internal static class OutputSetMana
{
    public static void AddTo(Permanent permanent, Player owner, ManaOutputSet set, ManaRiderDef? rider = null)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(set);
        foreach (var ability in Abilities(permanent, owner, set, rider)) permanent.AddAbility(ability);
    }

    /// <summary>The same abilities, for a caller that hands them out itself.</summary>
    internal static IEnumerable<ManaAbility> Abilities(Permanent permanent, Player owner, ManaOutputSet set, ManaRiderDef? riderDef = null)
    {
        var rider = riderDef?.Build(permanent);
        return (set is ManaOutputSet.CouldProduce { ColorsOnly: false } ? "WUBRGC" : "WUBRG")
            .Select(letter => Build(permanent, owner, set, letter, riderDef, rider))
            .Append(Nothing(permanent, owner, set));
    }

    // CR 106.5 — a line that would make mana of no type makes none. Its condition is when the
    // ability is the one to use, not which mana it makes, so it is no ConditionIsOutput.
    private static ManaAbility Nothing(Permanent permanent, Player owner, ManaOutputSet set) =>
        new(permanent, owner, ManaCost.Zero, set switch
        {
            ManaOutputSet.CommanderIdentity => NoIdentity(permanent, owner),
            ManaOutputSet.CouldProduce could => ManaRead.CouldProduceNothing(permanent, owner, could),
            _ => throw new ArgumentOutOfRangeException(nameof(set), set, "Unknown mana output set."),
        })
        {
            ForEmptySet = true,
            RebuildFor = (copy, you) => Nothing(copy, you, set),
        };

    // The rider of one permanent is one instance: the units of its five abilities are spent for the same words.
    private static ManaAbility Build(Permanent permanent, Player owner, ManaOutputSet set, char letter,
        ManaRiderDef? riderDef, ManaRider? rider)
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
            Reads = set,
            Rider = rider,
            RebuildFor = (copy, you) => Build(copy, you, set, letter, riderDef, riderDef?.Build(copy)),
        };
    }

    // CR 903.4 — the color identity of the controller's commanders, fixed for the game.
    private static Func<bool> InIdentity(Permanent permanent, Player owner, ColorSet color) =>
        ManaRead.FixedChoice(() => (CommanderIdentityMana.IdentityOf(permanent.Controller ?? owner) & color) != 0);

    private static Func<bool> NoIdentity(Permanent permanent, Player owner) =>
        ManaRead.FixedChoice(() => CommanderIdentityMana.IdentityOf(permanent.Controller ?? owner) == default);
}
