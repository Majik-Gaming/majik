using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"return a creature you control to its owner's hand", "another permanent", two, three or up to two (CR 608.2d): the
/// controller chooses as the ability resolves. Nothing is targeted.</summary>
internal sealed class ReturnChosenRow : TriggerInstructionRow
{
    internal override string Id => "return-chosen";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnChosenToOwnersHand;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ReturnChosenToOwnersHand;

    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves.
    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReturnYouControlWords.Read(phrase, session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnChosenToOwnersHand chosen ? ReturnYouControlWords.Write(chosen) : null;
}
