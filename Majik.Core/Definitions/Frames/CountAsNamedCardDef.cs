using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>CR 113.6b, 201.2a, 608.2h. A card supplies an additional name to specific spell counts in graveyards.</summary>
public sealed record CountAsNamedCardDef(string Spell, string CountedName) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) => context.Add(new Contribution(this));

    internal bool Counts(string name, ObjectNames spellNames) => CountedName == name && spellNames.Has(Spell);

    internal sealed record Contribution(CountAsNamedCardDef Definition) : IAbility
    {
        internal static bool Counts(ICard card, string name, ObjectNames spellNames)
        {
            var abilities = card.Abilities;
            for (var index = 0; index < abilities.Count; index++)
                if (abilities[index] is Contribution contribution && contribution.Definition.Counts(name, spellNames))
                    return true;
            return false;
        }
    }
}
