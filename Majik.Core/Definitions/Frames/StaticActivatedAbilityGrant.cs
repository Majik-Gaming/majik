using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 611.3a and 613.1f. Matching permanents have the quoted activated ability.</summary>
internal sealed record StaticActivatedAbilityGrant(
    ObjectFilter Recipients, ActivatedAbilityDef Activation) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Activation.Reads;
    internal string QuotedText => Grammar.Engine.Start().Render(NodeKind.Ability, Activation);

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [new(AbilityEffects.GrantDefinition(Selector.Permanents(Recipients), Activation))];

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this,
            source => [AbilityEffects.PermanentsHave(source, Recipients, Granted(Activation))],
            requireAbility: true);

    /// <summary>The quoted activated ability as a static ability gives it, each bearer's own (CR 113.7, 113.8).</summary>
    internal static GrantedAbility Granted(ActivatedAbilityDef activation)
    {
        // A quoted ability is offered and shown by its printed words (CR 113.1).
        var text = Grammar.Engine.Start().Render(NodeKind.Ability, activation);
        return GrantedAbility.Activated(text, bearer =>
        {
            var you = bearer.Controller ?? bearer.Owner!;
            return activation.Bind(bearer, you, text);
        });
    }
}
