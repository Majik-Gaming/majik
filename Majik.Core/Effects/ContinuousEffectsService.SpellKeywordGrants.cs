using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Simulation;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    internal sealed record SpellKeywordGrant(Permanent Source, StaticSpellKeywordGrantDef.Grant Ability);

    private List<SpellKeywordGrant>? _spellKeywordGrants;
    internal IReadOnlyList<SpellKeywordGrant>? SpellKeywordGrants => _spellKeywordGrants;

    // CR 113.6b, 707.2. Only active faces register; a copied face has its own receipt.
    internal Action RegisterSpellKeywordGrant(Permanent source, StaticSpellKeywordGrantDef.Grant ability)
    {
        var grant = new SpellKeywordGrant(source, ability);
        (_spellKeywordGrants ??= []).Add(grant);
        return () => _spellKeywordGrants.Remove(grant);
    }

    internal void CarrySpellKeywordGrantsInto(ContinuousEffectsService copy, SimRebinder rebinder)
    {
        if (_spellKeywordGrants is not { Count: > 0 } grants) return;
        copy._spellKeywordGrants = new(grants.Count);
        foreach (var grant in grants) copy._spellKeywordGrants.Add(rebinder.Bound(grant));
    }
}
