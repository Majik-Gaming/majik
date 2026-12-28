using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Discover N" after any event of the product (CR 603.3a, 608.2g, 701.57). The free cast may make the event
/// again, as it does for "whenever you cast a spell". That is no forced loop: the cast is a choice (CR 701.57a, 104.4b),
/// and a card cast or put into the hand has left the library.</summary>
internal sealed class DiscoverRow : TriggerInstructionRow
{
    internal override string Id => "discover";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Discover;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Discover { Amount: QuantityDef.Fixed, Then: null };

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => DiscoverEffectFamily.ReadInstruction(phrase.Text);
}
