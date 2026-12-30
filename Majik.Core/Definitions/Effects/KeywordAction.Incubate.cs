using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Incubate : KeywordActionKind;
}

/// <summary>CR 701.53a: "incubate N" creates an Incubator token that enters with N +1/+1 counters (CR 111.10i). It is one
/// creation, so a doubler of tokens and one of counters each work once (CR 614.16).</summary>
internal sealed class IncubateKeywordCase : KeywordActionCase<KeywordActionKind.Incubate>
{
    private const string Verb = "incubate ";

    internal override string Id => KeywordActionFamilies.Incubate;
    internal override string Prefix => Verb;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Trigger;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith(Verb, StringComparison.OrdinalIgnoreCase)
        && FixedNumber(phrase.Text.AsSpan(Verb.Length)) is > 0 and var count
            ? new(new KeywordActionKind.Incubate(), Amount: QuantityDef.Of(count)) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Action: KeywordActionKind.Incubate, Subject: null, Amount: QuantityDef.Fixed { Value: > 0 } };

    // The Incubator it makes is an artifact, so an event that a new token could be again does not hand this (CR 104.4b).
    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.NewToken;

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        FormattableString.Invariant($"{Verb}{effect.Amount!.Printed}");

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        var player = context.Controller;
        if (!player.IsInGame) return;
        var count = effect.Amount!.Evaluate(context);
        await new CreatePredefinedTokenEffect(PredefinedToken.Incubator, 1, plusOneCounters: count)
            .ExecuteAsync(context.Resolution).ConfigureAwait(false);
        player.Bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Incubate, player, count, []));
    }
}
