using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3a and 613.1f. The current set of permanents has the named keyword.</summary>
internal sealed record StaticKeywordGrant(ObjectFilter Affected, string KeywordName) : FrameDef
{
    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [new(AbilityEffects.GrantDefinition(Selector.Permanents(Affected), new AbilityDef.Keyword(KeywordName)))];

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Affected, GrantedAbility.Keyword(KeywordName))],
            requireAbility: true);
}
