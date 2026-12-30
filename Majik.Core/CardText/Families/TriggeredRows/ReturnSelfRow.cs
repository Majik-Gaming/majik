using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"return this [permanent] to its owner's hand" (CR 400.3): the source, if it is still that permanent as the
/// ability resolves (CR 400.7).</summary>
internal sealed class ReturnSelfRow : TriggerInstructionRow
{
    internal override string Id => "return-self";

    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["return "];
    internal override bool MatchesJoined(EffectDef effect) => Matches(effect);

    internal override TriggerOffer Needs(EffectDef effect) =>
        Named((effect as EffectDef.ReturnSelfToOwnersHand)?.PrintedReference, TriggerOffer.SourcePermanent);

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnSelfToOwnersHand;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ReturnSelfToOwnersHand;

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
