using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One triggered instruction that creates several kinds of token at once (CR 701.7a).</summary>
internal sealed class TokensTogetherRow : TriggerInstructionRow
{
    internal override string Id => "tokens-together";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateTokensTogether;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal static bool BindsCount(TriggeredAbilityDef frame) => frame.Effect is EffectDef.CreateTokensTogether
        && WatchedEventPartition.Matches(frame);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken | effect.EventAmountNeeds
        | (effect.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.CreateTokensTogether>(NodeKind.Effect, phrase with { ReadsTokenBatchAmount = true });
}
