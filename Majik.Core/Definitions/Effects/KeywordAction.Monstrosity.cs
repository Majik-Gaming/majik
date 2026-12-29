using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Monstrosity : KeywordActionKind;
}

/// <summary>CR 701.37. The source becomes monstrous once per permanent incarnation.</summary>
internal sealed class MonstrosityKeywordCase : KeywordActionCase<KeywordActionKind.Monstrosity>
{
    internal override string Id => "monstrosity";
    internal override string Prefix => "monstrosity ";
    internal override InstructionHost Hosts => InstructionHost.Activation;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        FixedNumber(phrase.Text.AsSpan(Prefix.Length)) is var count and >= 0
            ? new(new KeywordActionKind.Monstrosity(), new Affected.ThisObject(), QuantityDef.Of(count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) =>
        effect is { Subject: Affected.ThisObject { PrintedReference: null }, Amount: QuantityDef.Fixed { Value: >= 0 } };
    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.SourcePermanent;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        FormattableString.Invariant($"{Prefix}{effect.Amount!.Printed}");

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
        EffectDef.Monstrosity.Value(source, givesUp, effect.Amount!.Printed!.Value);

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        EffectDef.Monstrosity.Apply(context, effect.Amount!.Evaluate(context));
}
