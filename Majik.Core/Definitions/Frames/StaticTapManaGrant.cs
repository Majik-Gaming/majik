using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 605.1a, 611.3a, 613.1f. Each current member can tap itself for one mana of the fixed type.</summary>
internal sealed record StaticTapManaGrant(ObjectFilter Affected, ManaColor Color) : FrameDef
{
    internal TapManaDef Granted => new(Seq.Of(CostSymbol.Of(Color).ToString()));

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, source => [Effect(source)], requireAbility: true);

    private DefinedStaticEffect Effect(Permanent source)
    {
        // Each registration has its own granted definition instance, even when several copies grant the same mana.
        var definition = Granted;
        var mana = ManaCost.Parse(definition.Outputs[0]);
        return AbilityEffects.PermanentsHave(source, Affected, new GrantedAbility(definition,
            bearer => [new ManaAbility(bearer, bearer.Controller ?? bearer.Owner!, mana,
                ManaRead.GrantedTap(source, bearer, definition, Affected))]));
    }
}
