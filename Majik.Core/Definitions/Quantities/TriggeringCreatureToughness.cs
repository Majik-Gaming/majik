using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The toughness of the creature named by this firing, as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record TriggeringCreatureToughness : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            if (context.Resolution.TriggeringObject is not { } creature) return 0;
            if (creature.HasStayedIn(ZoneType.Battlefield))
                return ObjectViews.CreatureBodyOf(creature.Card, creature.Object).Toughness ?? 0;

            return creature.Card.Memory?.Of(creature.Object) is { Zone: ZoneType.Battlefield } last
                ? last.Status.Toughness ?? 0
                : 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.TriggeringCreatureToughness()";
    }
}
