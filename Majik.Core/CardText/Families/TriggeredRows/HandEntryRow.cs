using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You may put a (kind of) card from your hand onto the battlefield" (CR 400.2, 608.2d), tapped or not. "May" is
/// part of the record, so the frame's own "you may" stays unused and the player is asked once.</summary>
internal sealed class HandEntryRow : TriggerInstructionRow
{
    internal override string Id => "hand-entry";

    internal override bool SaysItsOwnMay => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPutFromHand or EffectDef.HandEntryWithEndStep;

    internal override bool Matches(EffectDef effect) => HandEntryEndStepWords.Accepts(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you may put ", StringComparison.Ordinal)
            ? (EffectDef?)HandEntryEndStepWords.Read(phrase.Text)
                ?? session.Read<EffectDef.MayPutFromHand>(NodeKind.Effect, phrase)
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.HandEntryWithEndStep delayed ? HandEntryEndStepWords.Words(delayed)
            : HandEntryEffectFamily.Words((EffectDef.MayPutFromHand)effect);
}
