using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Read the delayed sentence separately from the entry and its own qualifiers (CR 513.2, 603.7a).</summary>
internal static class HandEntryEndStepWords
{
    internal static EffectDef.HandEntryWithEndStep? Read(string words)
    {
        EntrantAtNextEndStep rider;
        if (words.EndsWith(EntrantAtNextEndStep.BottomThenDraw.Sentence, StringComparison.Ordinal))
            rider = new EntrantAtNextEndStep.BottomThenDraw();
        else if (SacrificeWording(words) is { } wording)
            rider = new EntrantAtNextEndStep.Sacrifice(wording);
        else return null;

        if (HandEntryEffectFamily.Read(words[..^rider.Rider.Length]) is not { } entry) return null;
        var delayed = new EffectDef.HandEntryWithEndStep(entry, rider);
        return Accepts(delayed) ? delayed : null;
    }

    internal static bool MayHaveRider(ReadOnlySpan<char> words) =>
        words.EndsWith(EntrantAtNextEndStep.BottomThenDraw.Sentence, StringComparison.Ordinal) || SacrificeWording(words) is not null;

    private static EntrantAtNextEndStep.SacrificeSubject? SacrificeWording(ReadOnlySpan<char> words)
    {
        if (TokenFateWords.Split(words, out var how, out var when, out var subject) >= 0
            && how == TokenFateAction.Sacrifice && when == TokenFateTiming.NextEndStep)
            return subject switch
            {
                "it" => EntrantAtNextEndStep.SacrificeSubject.It,
                "that creature" => EntrantAtNextEndStep.SacrificeSubject.ThatCreature,
                "the creature" => EntrantAtNextEndStep.SacrificeSubject.TheCreature,
                "that artifact" => EntrantAtNextEndStep.SacrificeSubject.ThatArtifact,
                _ => null,
            };
        return words.EndsWith(EntrantAtNextEndStep.Sacrifice.CreatureAfterTiming, StringComparison.Ordinal)
            ? EntrantAtNextEndStep.SacrificeSubject.CreatureAfterTiming : null;
    }

    internal static bool AcceptsEntry(EffectDef.MayPutFromHand entry) =>
        HandEntryRows.Plain(entry) || HandEntryRows.WithHaste(entry);

    internal static bool Accepts(EffectDef effect) =>
        effect is EffectDef.HandEntryWithEndStep delayed && AcceptsEntry(delayed.Entry)
            && RiderNamesEntrant(delayed.Entry, delayed.Delayed)
        || effect is EffectDef.MayPutFromHand put && AcceptsEntry(put);

    private static bool RiderNamesEntrant(EffectDef.MayPutFromHand entry, EntrantAtNextEndStep rider) => rider switch
    {
        EntrantAtNextEndStep.Sacrifice { Subject: EntrantAtNextEndStep.SacrificeSubject.ThatArtifact } =>
            HandEntryHasteWords.Guarantees(entry.What, CardType.Artifact),
        EntrantAtNextEndStep.Sacrifice { Subject: not EntrantAtNextEndStep.SacrificeSubject.It } =>
            HandEntryHasteWords.Guarantees(entry.What, CardType.Creature),
        _ => true,
    };

    internal static string? Words(EffectDef.HandEntryWithEndStep effect) =>
        Accepts(effect) && HandEntryEffectFamily.Words(effect.Entry) is { } entry ? entry + effect.Delayed.Rider : null;
}
