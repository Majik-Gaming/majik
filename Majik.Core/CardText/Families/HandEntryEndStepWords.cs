using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Read the delayed sentence separately from the entry and its own qualifiers (CR 513.2, 603.7a).</summary>
internal static class HandEntryEndStepWords
{
    internal static EffectDef.HandEntryWithEndStep? Read(string words)
    {
        if (!MayHaveRider(words)) return null;
        var entryWords = words[..^EntrantAtNextEndStep.BottomThenDraw.Sentence.Length];
        return HandEntryEffectFamily.Read(entryWords) is { } entry && AcceptsEntry(entry)
            ? new EffectDef.HandEntryWithEndStep(entry, new EntrantAtNextEndStep.BottomThenDraw()) : null;
    }

    internal static bool MayHaveRider(ReadOnlySpan<char> words) =>
        words.EndsWith(EntrantAtNextEndStep.BottomThenDraw.Sentence, StringComparison.Ordinal);

    internal static bool AcceptsEntry(EffectDef.MayPutFromHand entry) =>
        HandEntryRows.Plain(entry) || HandEntryRows.WithHaste(entry);

    internal static bool Accepts(EffectDef effect) =>
        effect is EffectDef.HandEntryWithEndStep delayed && AcceptsEntry(delayed.Entry)
        || effect is EffectDef.MayPutFromHand put && AcceptsEntry(put);

    internal static string? Words(EffectDef.HandEntryWithEndStep effect) =>
        Accepts(effect) && HandEntryEffectFamily.Words(effect.Entry) is { } entry ? entry + effect.Delayed.Rider : null;
}
