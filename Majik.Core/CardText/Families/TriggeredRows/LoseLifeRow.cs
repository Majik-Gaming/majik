using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>You or each opponent lose a fixed amount of life (CR 119.3). Read only as a step, so the row reads it.</summary>
internal sealed class LoseLifeRow : TriggerInstructionRow
{
    internal override string Id => "lose-life";
    internal override bool Records(EffectDef effect) => effect is EffectDef.LoseLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.LoseLife
        { Who: LifeLosers.You or LifeLosers.EachOpponent, Amount: QuantityDef.Fixed { Value: > 0 } };
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each opponent loses ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true })
            : null;
}
