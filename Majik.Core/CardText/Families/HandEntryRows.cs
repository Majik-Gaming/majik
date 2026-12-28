using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The shape of a card put from the hand that the rows of the spell, trigger and activated frames play.</summary>
internal static class HandEntryRows
{
    /// <summary>One card, tapped or not, with a printed bound or none. It records no ability and joins no combat: those are
    /// rows of their own events (<c>TriggeredRows</c>).</summary>
    internal static bool Plain(EffectDef.MayPutFromHand put) => put is
    {
        StampsEntry: false, EntersTappedAndAttacking: false, MaximumCount: null,
        MaximumManaValue: null or QuantityDef.Fixed { Value: > 0 }, AdditionalCounters.Count: 0, HasteDuration: null,
    };

    /// <summary>One entry whose haste rider is part of the same resolving instruction (CR 611.2c).</summary>
    internal static bool WithHaste(EffectDef.MayPutFromHand put) => put is
    {
        HasteDuration: not null, AdditionalCounters.Count: 0, MaximumManaValue: null or QuantityDef.Fixed { Value: > 0 },
    } && HandEntryHasteWords.IsSupported(put);

    /// <summary>Two fixed instructions (CR 121.2, 608.2c): draw first, then choose from the current hand.
    /// The optional entry keeps its own count, filter and tapped flag (CR 603.6a, 614.12).</summary>
    internal static bool IsDrawThenEntry(EffectDef effect) => effect is EffectDef.Instructions
    {
        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed { Value: > 0 } }, EffectDef.MayPutFromHand put],
        Joins: [EffectDef.StepJoin.Sentence or EffectDef.StepJoin.SentenceThen or EffectDef.StepJoin.CommaThen],
        Subjects.Count: 0,
    } && (Plain(put) || Counted(put));

    internal static bool IsDrawThenCountedEntry(EffectDef effect) => IsDrawThenEntry(effect)
        && ((EffectDef.Instructions)effect).Steps[1] is EffectDef.MayPutFromHand { MaximumCount: not null };

    private static bool Counted(EffectDef.MayPutFromHand put) => put is
    {
        StampsEntry: false, EntersTappedAndAttacking: false,
        MaximumCount: QuantityDef.Fixed { Value: > 0 }, MaximumManaValue: null, AdditionalCounters.Count: 0, HasteDuration: null,
    };

    private static GrammarStepReader Steps => new(static step =>
        step is EffectDef.Draw { Count: QuantityDef.Fixed } || step is EffectDef.MayPutFromHand put
            && (Plain(put) || Counted(put)));

    internal static bool HasCountedEntryWords(string text) => text.StartsWith("draw ", StringComparison.Ordinal)
        && (text.Contains("You may put up to ", StringComparison.Ordinal)
            || text.Contains("you may put up to ", StringComparison.Ordinal));

    internal static EffectDef.Instructions? ReadDrawThenEntry(Phrase words, IGrammar grammar) =>
        OrderedSteps.Read(words, grammar, Steps) is { } joined && IsDrawThenEntry(joined) ? joined : null;

    internal static string? RenderDrawThenEntry(EffectDef.Instructions steps, IRenderer renderer) =>
        OrderedSteps.Render(steps, renderer, Steps);
}
