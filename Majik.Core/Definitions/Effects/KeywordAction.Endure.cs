using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Endure : KeywordActionKind;
}

/// <summary>CR 701.63. The named permanent endures, using its last controller if it left.</summary>
internal sealed class EndureKeywordCase : KeywordActionCase<KeywordActionKind.Endure>
{
    private const string Verb = " endures";
    internal const string PronounPrefix = "it" + Verb + " ";

    // CR 701.63a: an upkeep names no permanent except the source of the ability.
    internal static bool UpkeepNamesSource(TriggerDef trigger) =>
        trigger is TriggerDef.EachUpkeep or TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep };
    private const string CountedX = "X" + CountedSentence.WhereX + QuantityDef.AllSourceCounters.Words;

    internal override string Id => "endure";
    internal override string Suffix => Verb + " X";
    internal override string NumberedSuffix => Verb;
    internal override string CountedSuffix => Verb + " " + CountedX;
    internal override InstructionHost Hosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override string JoinedPrefix => "this creature endures ";
    internal override string OptionalQuestion => "endure";

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var split = phrase.Text.IndexOf(Verb + " ", StringComparison.Ordinal);
        if (split <= 0 || ReadSubject(phrase.Text[..split], phrase, session) is not { } subject) return null;
        var words = phrase.Text.AsSpan(split + Verb.Length + 1);
        QuantityDef? amount = words.SequenceEqual("X") ? QuantityDef.AnnouncedX : CountQuantityFamily.Printing(words);
        if (words.SequenceEqual("0")) amount = QuantityDef.Of(0);
        if (words.SequenceEqual(CountedX))
            amount = new QuantityDef.AllSourceCounters();
        return amount is not null ? new(new KeywordActionKind.Endure(), subject, amount) : null;
    }

    internal override bool Matches(EffectDef.KeywordAction effect) =>
        effect.Subject is Affected.ThisObject or Affected.TriggeringPermanent
        && effect.Amount is QuantityDef.Fixed { Value: >= 0 and <= CountQuantityFamily.Largest }
            or QuantityDef.X or QuantityDef.AllSourceCounters;

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer)
    {
        var amount = effect.Amount!;
        var words = amount.Printed is { } value ? DefinitionLiterals.Number(value) : "X";
        if (amount.SourceCountWords is { } count) words += CountedSentence.WhereX + count;
        return SubjectWords(effect.Subject, renderer) + Verb + " " + words;
    }

    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => base.Needs(effect)
        | (effect.Amount is QuantityDef.AllSourceCounters ? TriggerOffer.Source : TriggerOffer.None)
        | (effect.Amount is QuantityDef.X ? TriggerOffer.AnnouncedX : TriggerOffer.None);

    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, ICard source,
        Func<Permanent, bool>? givesUp) => CounterActionPolicy.GrowthValue(effect.Amount?.Printed ?? 1);

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        effect.Subject!.NamedObject(context) is (Permanent permanent, { } objectRef)
            ? CounterActions.EndureAsync(permanent, objectRef, effect.Amount!.Evaluate(context), context.Resolution)
            : ValueTask.CompletedTask;
}
