using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Incubate : KeywordActionKind
    {
        public bool Twice { get; init; }
    }
}

/// <summary>CR 701.53a: "incubate N" creates an Incubator token that enters with N +1/+1 counters (CR 111.10i). It is one
/// creation, so a doubler of tokens and one of counters each work once (CR 614.16).</summary>
internal sealed class IncubateKeywordCase : KeywordActionCase<KeywordActionKind.Incubate>
{
    private const string Verb = "incubate ";

    internal override string Id => KeywordActionFamilies.Incubate;
    internal override string Prefix => Verb;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Verb;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        if (!InstructionRows.Starts(phrase.Text, Verb)) return null;
        if (FixedNumber(phrase.Text.AsSpan(Verb.Length)) is >= 0 and var count)
            return new(new KeywordActionKind.Incubate(), Amount: QuantityDef.Of(count));
        if (CountedSentence.ReadWhereX(phrase, session, readsObjectAmount: true) is not { } counted
            || counted.Head[Verb.Length..] is not ("X" or "X twice")) return null;
        return new(new KeywordActionKind.Incubate { Twice = counted.Head.EndsWith(" twice", StringComparison.Ordinal) },
            Amount: counted.Amount);
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Subject is null
        && effect.Amount is { } amount
        && (effect.Action is KeywordActionKind.Incubate { Twice: false }
            && amount is QuantityDef.Fixed { Value: >= 0 } or QuantityDef.SourcePower or QuantityDef.TriggeringSpellManaValue
            || amount is QuantityDef.InView && CountQuantityFamily.IsCounted(amount));

    // The Incubator enters as a noncreature artifact. The event must not watch its own creation (CR 104.4b).
    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.NoIncubator
        | (effect.Amount?.ObjectAmountOffer ?? TriggerOffer.None)
        | (effect.Amount?.EventAmountOffer ?? TriggerOffer.None);

    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, ICard source,
        Func<Permanent, bool>? givesUp) => 1 + Math.Max(0, effect.Amount?.Printed ?? 0);

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        effect.Amount is QuantityDef.Fixed { Value: var amount }
            ? Verb + DefinitionLiterals.Number(amount)
            : CountedSentence.Insert(effect.Action is KeywordActionKind.Incubate { Twice: true } ? Verb + "X twice" : Verb + "X",
                effect.Amount!, CountedSentence.Placement.DefinedX, renderer);

    internal override string Source(KeywordActionKind action, DefinitionSourceWriter writer) =>
        action is KeywordActionKind.Incubate { Twice: true } ? "new KeywordActionKind.Incubate { Twice = true }"
            : base.Source(action, writer);

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        var player = context.Controller;
        if (!player.IsInGame) return;
        var count = Math.Max(0, effect.Amount!.Evaluate(context));
        var times = effect.Action is KeywordActionKind.Incubate { Twice: true } ? 2 : 1;
        // CR 608.2c: each action is its own creation, using the same value of X.
        for (var i = 0; i < times && player.IsInGame; i++)
        {
            await TokenFactory.CreatePredefinedAsync(PredefinedToken.Incubator, player, 1, context.Resolution,
                entersTapped: false, plusOneCounters: count).ConfigureAwait(false);
            player.Bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Incubate, player, count, []));
        }
    }
}
