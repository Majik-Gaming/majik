using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class EntryRevealFirstLandPartition : TriggeredLinePartition
{
    internal const string Name = "entry-reveal-first-land";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame is { When: TriggerDef.EntersSelf, Effect: EffectDef.RevealFirstLandTapped };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this creature" },
        Effect: EffectDef.RevealFirstLandTapped,
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };
}
