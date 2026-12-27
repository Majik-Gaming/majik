using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class EntryRevealFirstLandPartition : TriggeredLinePartition
{
    internal const string Name = "entry-reveal-first-land";
    internal override string Id => Name;

    // Reserve unproved pairings so another partition cannot claim them as a more general entry instruction.
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.RevealFirstLandTapped && !AttackRevealFirstLandRow.ReadsEvent(frame.When, frame.If);

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this creature" },
        Effect: EffectDef.RevealFirstLandTapped,
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };
}
