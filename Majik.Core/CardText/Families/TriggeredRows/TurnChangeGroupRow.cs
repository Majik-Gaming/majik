using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"creatures you control get ...": the permanents the words pick as the ability resolves, and no others
/// (CR 611.2c). A change that shrinks a group is not read here: a sweep that kills has its own item.</summary>
internal sealed class TurnChangeGroupRow : TurnChangeInstructionRow
{
    internal override string Id => "turn-change-group";

    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override bool MatchesJoined(EffectDef effect) => effect is not EffectDef.WhereX && Matches(effect);

    // "Other" is measured from the source (CR 113.7a).
    internal override TriggerOffer Needs(EffectDef effect) =>
        base.Needs(effect) | (TurnChangeRows.Of(effect)!.Who is Affected.Each { Filter: ZoneSelector { Filter: var filter } }
        && LiveDefinition.ReadsTheSource(filter) ? TriggerOffer.Source : TriggerOffer.None);

    protected override bool Holds(TurnChange change) =>
        change is { Who: Affected.Each { ManaValue: null } }
        && (change.Amount is not null || change is { Power: >= 0, Toughness: >= 0 });
}
