using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3a and 613.1f. Matching permanents have the quoted activated ability.</summary>
internal sealed record StaticActivatedAbilityGrant(
    ObjectFilter Recipients, ActivatedAbilityDef Activation, string QuotedText) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Activation.Reads;

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients,
                GrantedAbility.Activated(QuotedText,
                    bearer => Activation.Bind(bearer, bearer.Controller ?? bearer.Owner!, QuotedText)))],
            requireAbility: true);
}
