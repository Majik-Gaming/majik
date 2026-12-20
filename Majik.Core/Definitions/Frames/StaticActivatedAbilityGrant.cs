using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3a and 613.1f. Matching permanents have the quoted activated ability.</summary>
internal sealed record StaticActivatedAbilityGrant(
    ObjectFilter Recipients, ActivatedAbilityDef Activation) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Activation.Reads;
    internal string QuotedText => Grammar.Engine.Start().Render(NodeKind.Ability, Activation);

    internal override void Materialize(FrameBuildContext context)
    {
        var text = QuotedText;
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients,
                GrantedAbility.Activated(text,
                    bearer => Activation.Bind(bearer, bearer.Controller ?? bearer.Owner!, text)))],
            requireAbility: true);
    }
}
