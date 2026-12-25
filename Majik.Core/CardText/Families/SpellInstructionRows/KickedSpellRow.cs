using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "B. If this spell was kicked, K." and its two "instead" forms (CR 702.33e, 702.33g): the spell as it reads unkicked and,
/// as <see cref="SpellDef.Kicked"/>, as it reads kicked. Each of B and K is read by the family that already reads it as a
/// line of its own, so it keeps that proof and no instruction has a second reader. An extra K is done after B and its
/// targets follow B's (CR 601.2c, 608.2c); a replacing K is the whole kicked spell.
/// </summary>
internal sealed class KickedSpellRow : SpellInstructionRow
{
    private const string Clause = ". If this spell was kicked, ";

    private const string ItClause = ". If it was kicked, ";

    internal override string Id => RowId;

    internal const string RowId = "kicked";

    internal override bool ReadsKicked => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.Contains(Clause, StringComparison.Ordinal) || paragraph.Contains(ItClause, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => null;

    internal override (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        var clause = words.Contains(Clause, StringComparison.Ordinal) ? Clause : ItClause;
        var at = words.IndexOf(clause, StringComparison.Ordinal);
        if (at < 0 || words.IndexOf(clause, at + 1, StringComparison.Ordinal) >= 0) return null;
        var rest = words[(at + clause.Length)..];
        var wording = KickedWording.Extra;
        if (rest.StartsWith("instead ", StringComparison.Ordinal))
            (wording, rest) = (KickedWording.InsteadBefore, rest["instead ".Length..]);
        else if (rest.EndsWith(" instead", StringComparison.Ordinal))
            (wording, rest) = (KickedWording.InsteadAfter, rest[..^" instead".Length]);

        if (Half(words[..at], face) is not { } printed) return null;
        if (wording != KickedWording.Extra
            && KickedAmountForms.Read(printed.Spell, words[..at], rest, face) is { } changed)
        {
            // "It" names the spell only in the self-damage form, never a permanent mentioned in B.
            if (clause == ItClause && printed.Spell.Effect is not EffectDef.DealDamage { Recipient: Affected.Each }) return null;
            var name = printed.Reading.Self ?? (printed.Spell.Effect is EffectDef.DealDamage ? face.Name : null);
            return (new SpellDef(printed.Spell.Targets, printed.Spell.Effect, changed, wording), name);
        }

        if (clause == ItClause || Half(rest, face) is not { } kicked) return null;
        // The name the paragraph calls its card by (CR 201.5), which an effect need not keep.
        var self = printed.Reading.Self ?? kicked.Reading.Self;
        if (kicked.Reading.Self is { } other && other != self) return null;
        var whole = wording == KickedWording.Extra ? Both(face, printed, kicked) : kicked.Spell;
        return whole is null ? null : (new SpellDef(printed.Spell.Targets, printed.Spell.Effect, whole, wording), self);
    }

    // B then K, two sentences of one paragraph (CR 608.2c). A K with targets reads again after B's (CR 601.2c); one with
    // none leaves B's targets as they are, whatever family read them.
    private static SpellDef? Both(
        CardEntity face, (LineReading Reading, SpellDef Spell) printed, (LineReading Reading, SpellDef Spell) kicked)
    {
        var (first, extra) = (printed.Spell, kicked.Spell);
        if (first.Effect is EffectDef.Sequence || extra.Effect is EffectDef.Sequence) return null;
        if (extra.Targets.Count == 0) return Sentences(first.Targets, first.Effect, extra.Effect);
        return SpellParagraphs.Compose(face, [printed, kicked], DefinitionGenerator.Readers) is
            { Effect: EffectDef.Instructions steps } composed
                ? Sentences(composed.Targets, [.. steps.Steps])
                : null;
    }

    private static SpellDef Sentences(Seq<TargetSpec> targets, params EffectDef[] steps) => new(targets,
        new EffectDef.Instructions(new Seq<EffectDef>(steps))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence),
        });

    /// <summary>A half is a whole spell of one face: one reading with a spell definition, no modes and no kicker of its
    /// own.</summary>
    internal static (LineReading Reading, SpellDef Spell)? Half(string words, CardEntity face)
    {
        var card = new CardEntity
        {
            Name = face.Name, TypeLine = face.TypeLine, ManaCost = face.ManaCost, Layout = "normal",
            OracleText = SliceInfo.Sentence(words) + ".",
        };
        if (PrintedLines.Of(card).Where(line => line.Number > 0).ToArray() is not [var line]) return null;
        (LineReading Reading, SpellDef Spell)? found = null;
        foreach (var family in DefinitionGenerator.Readers)
        {
            if (family.Read(card, line) is not { } reading) continue;
            if (family.DefineSpell(reading) is not { Kicked: null, Effect: not EffectDef.Modal } spell) return null;
            if (found is { } other && (other.Reading != reading || other.Spell != spell)) return null;
            found = (reading, spell);
        }

        return found;
    }

    internal override bool Accepts(SpellDef spell) => spell.Kicked is not null;
}
