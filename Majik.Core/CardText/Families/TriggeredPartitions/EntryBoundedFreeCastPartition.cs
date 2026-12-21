using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.6a, 608.2g. An enchantment's own entry can offer a bounded cast during resolution.</summary>
internal sealed class EntryBoundedFreeCastPartition : TriggeredLinePartition
{
    internal const string Name = "entry-bounded-free-cast";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ExileUntilNonlandCastOrHand;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this enchantment" },
        Effect: EffectDef.ExileUntilNonlandCastOrHand,
        Optional: false, If: null, Word: null, Targets.Count: 0, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    };
}
