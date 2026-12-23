using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Two or more instructions joined in one sentence or two, done in printed order (CR 608.2c): each is a row of its own and
/// one <see cref="OrderedSteps"/> may join. "You may" before them is not proved, and no step takes a target.
/// </summary>
internal sealed class JoinedRow : TriggerInstructionRow
{
    internal override string Id => "joined";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Instructions;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Instructions joined && joined.Steps.All(step =>
        OrderedSteps.Independent(step) && TriggerProduct.InstructionOf(step) is not null);

    internal override TriggerOffer Needs(EffectDef effect) => ((EffectDef.Instructions)effect).Steps.Aggregate(
        TriggerOffer.None, (needs, step) => needs | TriggerProduct.InstructionOf(step)!.Needs(step));

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => OrderedSteps.Read(phrase, session);
}
