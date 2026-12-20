using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class EntryCounterHastePartition : TriggeredLinePartition
{
    internal const string Name = "entry-counter-haste";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => EntryCounterHasteSequence.IsSequence(frame.Effect);

    internal override bool Accepts(TriggeredAbilityDef frame) =>
        frame is { Optional: false, If: null, Word: null, Targets.Count: 0 }
        && EntryCounterHasteSequence.AppliesTo(frame.When) && Owns(frame);
}
