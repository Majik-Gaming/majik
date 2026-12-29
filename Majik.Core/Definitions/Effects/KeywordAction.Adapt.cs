using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Adapt : KeywordActionKind;
}

/// <summary>CR 701.46. Check the original permanent for +1/+1 counters as the ability resolves.</summary>
internal sealed class AdaptKeywordCase : KeywordActionCase<KeywordActionKind.Adapt>
{
    internal override string Id => KeywordActionFamilies.Adapt;
    internal override string Prefix => "adapt ";
    internal override InstructionHost Hosts => InstructionHost.Activation;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        FixedNumber(phrase.Text.AsSpan(Prefix.Length)) is var count and > 0
            ? new(new KeywordActionKind.Adapt(), new Affected.ThisObject(), QuantityDef.Of(count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) =>
        effect is { Subject: Affected.ThisObject { PrintedReference: null }, Amount: QuantityDef.Fixed { Value: > 0 } };
    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.SourcePermanent;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        FormattableString.Invariant($"{Prefix}{effect.Amount!.Printed}");

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
        source is Cards.Permanent { IsPresentOnBattlefield: true } permanent
        && givesUp?.Invoke(permanent) != true && permanent.Counters.Count(Counters.CounterType.PlusOnePlusOne) == 0
            ? 2 * effect.Amount!.Printed!.Value : 0;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        if (effect.Subject!.NamedObject(context) is (Majik.Core.Cards.Permanent permanent, { } subject))
            AdaptAction.Adapt(permanent, subject, effect.Amount!.Evaluate(context));
        return ValueTask.CompletedTask;
    }
}
