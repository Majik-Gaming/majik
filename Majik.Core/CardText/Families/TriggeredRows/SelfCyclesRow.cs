using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The card after it was cycled is the source (CR 702.29c). It is no battlefield permanent.</summary>
internal sealed class SelfCyclesRow : TriggerEventRow
{
    internal override string Id => "self-cycles";

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.Once | TriggerOffer.NewToken;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.SelfCycles;
}
