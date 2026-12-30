using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The words of one instruction read as a whole spell of one face, through every reader, for a line that holds several of
/// them (a kicked paragraph, a mode). The words count only when exactly one reading of them has a spell definition, so the
/// proof of each instruction is the proof of the family that reads it. Refused: a modal or kicked spell inside another.
/// </summary>
internal static class OneLineSpell
{
    internal static (LineReading Reading, SpellDef Spell)? Read(string words, CardEntity face) =>
        ReadWithFamily(words, face) is { } read ? (read.Reading, read.Spell) : null;

    internal static (WholeLineFamily Family, LineReading Reading, SpellDef Spell)? ReadWithFamily(string words, CardEntity face)
    {
        var key = (face.Name, face.TypeLine, face.ManaCost, words);
        var cache = LineReadingCache.Current;
        if (cache is not null && cache.OneLines.TryGetValue(key, out var known)) return known;
        var read = ReadUncached(words, face);
        if (cache is not null) cache.OneLines[key] = read;
        return read;
    }

    /// <summary>The words with their last period: none is added after a quotation, which ends the sentence itself.</summary>
    internal static string Ended(string words) => words.EndsWith('"') ? words : words + ".";

    private static (WholeLineFamily Family, LineReading Reading, SpellDef Spell)? ReadUncached(string words, CardEntity face)
    {
        var card = new CardEntity
        {
            Name = face.Name, TypeLine = face.TypeLine, ManaCost = face.ManaCost, Layout = "normal",
            OracleText = Ended(SliceInfo.Sentence(words)),
        };
        if (PrintedLines.Of(card).Where(line => line.Number > 0).ToArray() is not [var line]) return null;
        (WholeLineFamily Family, LineReading Reading, SpellDef Spell)? found = null;
        foreach (var family in DefinitionGenerator.Readers)
        {
            if (family.Read(card, line) is not { } reading) continue;
            if (family.DefineSpell(reading) is not { Kicked: null, Effect: not EffectDef.Modal } spell) return null;
            if (found is { } other && (other.Reading != reading || other.Spell != spell)) return null;
            found = (family, reading, spell);
        }

        return found;
    }
}
