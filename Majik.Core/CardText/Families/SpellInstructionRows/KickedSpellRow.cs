using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The optional sentence of a kicked spell (CR 702.33e, 702.33g). The ordinary readers bind its objects and
/// targets in the spell's printed order. Only the chosen form is announced and resolved (CR 601.2c, 608.2c).
/// </summary>
internal sealed class KickedSpellRow : SpellInstructionRow
{
    private const string IfKicked = "if this spell was kicked, ";
    private const string Clause = ". If this spell was kicked, ";
    private const string ItClause = ". If it was kicked, ";
    private const string IfBargained = "if this spell was bargained, ";
    private const string BargainClause = ". If this spell was bargained, ";
    private const string IfTeamwork = "if this spell was cast using teamwork, ";
    private const string TeamworkClause = ". If this spell was cast using teamwork, ";
    private const string UnlessTeamwork = " unless this spell was cast using teamwork";
    private const string PaidClause = ". If this spell's additional cost was paid, ";
    private const string Then = ". Then ";

    internal override string Id => RowId;
    internal const string RowId = "kicked";
    internal override bool ReadsKicked => true;
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(IfKicked, StringComparison.OrdinalIgnoreCase)
        || paragraph.Contains(Clause, StringComparison.Ordinal) || paragraph.Contains(ItClause, StringComparison.Ordinal)
        || paragraph.Contains(BargainClause, StringComparison.Ordinal)
        || paragraph.StartsWith(IfBargained, StringComparison.OrdinalIgnoreCase)
        || paragraph.Contains(TeamworkClause, StringComparison.Ordinal)
        || paragraph.StartsWith(IfTeamwork, StringComparison.OrdinalIgnoreCase)
        || paragraph.EndsWith(UnlessTeamwork + ".", StringComparison.Ordinal)
        || paragraph.Contains(PaidClause, StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => null;

    internal override (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        if (words.EndsWith(UnlessTeamwork, StringComparison.Ordinal)) return ReadUnlessTeamwork(words, face);
        var (kind, clause, start) = words.Contains(BargainClause, StringComparison.Ordinal)
                || words.StartsWith(IfBargained, StringComparison.Ordinal)
            ? (OptionalPriceKind.Bargain, BargainClause, IfBargained)
            : words.Contains(TeamworkClause, StringComparison.Ordinal) || words.StartsWith(IfTeamwork, StringComparison.Ordinal)
                ? (OptionalPriceKind.Teamwork, TeamworkClause, IfTeamwork)
                : words.Contains(PaidClause, StringComparison.Ordinal)
                    ? (OptionalPriceKind.Additional, PaidClause, PaidClause[2..])
                    : (OptionalPriceKind.Kicker, words.Contains(Clause, StringComparison.Ordinal) ? Clause : ItClause, IfKicked);
        var read = ReadLinked(words, face, clause, start);
        if (kind == OptionalPriceKind.Kicker || read is not { } result) return read;
        var spell = result.Spell;
        return (new SpellDef(spell.Targets, spell.Effect, spell.Kicked, spell.Wording, kind), result.Self);
    }

    private static (SpellDef Spell, string? Self)? ReadUnlessTeamwork(string words, CardEntity face)
    {
        var at = words.LastIndexOf(Then, StringComparison.Ordinal);
        if (at < 0 || at + Then.Length >= words.Length - UnlessTeamwork.Length
            || OneLineSpell.Read(words[..at], face) is not { } common
            || OneLineSpell.Read(words[..at] + ", then " + words[(at + Then.Length)..^UnlessTeamwork.Length], face) is not { } full)
            return null;
        return (new SpellDef(full.Spell.Targets, full.Spell.Effect, common.Spell, KickedWording.Extra, OptionalPriceKind.Teamwork),
            common.Reading.Self ?? full.Reading.Self);
    }

    private static (SpellDef Spell, string? Self)? ReadLinked(string words, CardEntity face, string clause, string start)
    {
        var at = words.IndexOf(clause, StringComparison.Ordinal);
        var leading = words.StartsWith(start, StringComparison.Ordinal);
        if (leading)
        {
            var end = words.IndexOf(". ", start.Length, StringComparison.Ordinal);
            if (at >= 0 || end < 0)
                return null;
            return Build(words[(end + 2)..], words[start.Length..end], face, leading: true, shortCondition: false);
        }

        return at < 0 || words.IndexOf(clause, at + 1, StringComparison.Ordinal) >= 0 ? null
            : Build(words[..at], words[(at + clause.Length)..], face, leading: false, shortCondition: clause == ItClause);
    }

    private static (SpellDef Spell, string? Self)? Build(
        string first, string rest, CardEntity face, bool leading, bool shortCondition)
    {
        var wording = KickedWording.Extra;
        if (!leading && rest.StartsWith("instead ", StringComparison.Ordinal))
            (wording, rest) = (KickedWording.InsteadBefore, rest["instead ".Length..]);
        else if (!leading && rest.EndsWith(" instead", StringComparison.Ordinal))
            (wording, rest) = (KickedWording.InsteadAfter, rest[..^" instead".Length]);

        if (wording != KickedWording.Extra && !shortCondition
            && KickedReplacements.Read(first, rest, face, wording) is { } replacement)
            return (replacement, first.StartsWith(face.Name + " deals ", StringComparison.Ordinal) ? face.Name : null);
        if (OneLineSpell.Read(first, face) is not { } printed) return null;
        var basis = printed.Spell;
        const string exception = "this effect doesn't affect combat damage that would be dealt by ";
        if (basis.Effect is EffectDef.PreventAllDamageThisTurn { Damage: { Kind: DamageKind.Combat,
                From.Kind: DamageEndpointKind.Any, To.Kind: DamageEndpointKind.Any } }
            && rest.StartsWith(exception, StringComparison.Ordinal)
            && OneLineSpell.Read(first + " except combat damage that would be dealt by " + rest[exception.Length..], face)
                is { Spell.Effect: EffectDef.PreventAllDamageThisTurn } spared)
            return (new SpellDef(basis.Targets, basis.Effect, spared.Spell, KickedWording.InsteadAfter), printed.Reading.Self);
        if (shortCondition && (wording == KickedWording.Extra
                || basis.Effect is not EffectDef.DealDamage { Recipient: Affected.Each })) return null;
        if (wording != KickedWording.Extra && KickedReferences.ThoseTokens(basis, rest) is { } tokens)
            return (new SpellDef(basis.Targets, basis.Effect, tokens, wording), printed.Reading.Self);
        if (wording != KickedWording.Extra && SpellInstructionRows.FixedDividedPreventionSpellRow.Instead(basis, rest) is { } shields)
            return (new SpellDef(basis.Targets, basis.Effect, shields, wording), printed.Reading.Self);
        if (wording == KickedWording.Extra && !leading
            && KickedReferences.DamageFromFirstTarget(basis, rest, face) is { } dependent)
            return (new SpellDef(basis.Targets, basis.Effect, dependent), face.Name);
        if (KickedReferences.Expand(first, basis, rest, face) is not { } expanded
            || leading && (expanded.NamesSource || expanded.ReusesTargets || expanded.SharesGroup || expanded.AnotherTarget)
            || wording != KickedWording.Extra && expanded.AnotherTarget
            || wording == KickedWording.Extra && expanded.NamesSource && rest.EndsWith(" damage", StringComparison.Ordinal))
            return null;

        var kickedWords = SliceInfo.Lower(expanded.Words);
        // A shared player slot is already narrowed by its own target. The damage reader can read the
        // general recipient and the resulting instruction still uses that same slot (CR 608.2b).
        var damageToPlayer = expanded.ReusesTargets && expanded.NamesSource
            && kickedWords.EndsWith(" damage to target player", StringComparison.Ordinal);
        var readWords = damageToPlayer ? expanded.Words[..^"target player".Length] + "any target" : expanded.Words;
        if ((OneLineSpell.Read(readWords, face) ?? ReadWideTurnChange(readWords, face, wording, basis)) is not { } kicked)
        {
            if (!expanded.ReusesTargets || wording != KickedWording.Extra) return null;
            // Some instructions are read as steps only. They still have to declare the same slot as the first one.
            var grammar = Grammar.Engine.Start(face);
            var phrase = new Phrase(readWords, face) { AsStep = true };
            var reader = new SpellStepReader(face.Name, basis.Targets);
            var step = readWords.StartsWith("put ", StringComparison.Ordinal)
                && readWords.Contains(" counter on each of ", StringComparison.Ordinal)
                ? grammar.Read<EffectDef.PutCounters>(NodeKind.Effect, phrase)
                : reader.Read(phrase, grammar);
            if (step is null || basis.Targets != new Seq<TargetSpec>(grammar.Targets)) return null;
            return (new SpellDef(basis.Targets, basis.Effect, Sentences(basis.Targets, basis.Effect, step)),
                printed.Reading.Self);
        }
        var self = printed.Reading.Self ?? kicked.Reading.Self;
        if (self is null && expanded.NamesSource && first.StartsWith(face.Name + " deals ", StringComparison.Ordinal))
            self = face.Name;
        if (kicked.Reading.Self is { } other && other != self && !expanded.NamesSource) return null;

        var addition = kicked.Spell;
        if (damageToPlayer) addition = new SpellDef(basis.Targets, addition.Effect);
        if (shortCondition && (basis.Effect is not EffectDef.DealDamage damage
                || addition.Effect is not EffectDef.DealDamage changed
                || changed.Recipient != damage.Recipient || changed.Players != damage.Players))
            return null;
        if (expanded.ReusesTargets && addition.Targets != basis.Targets
            || expanded.SharesGroup && (TurnChangeRows.Of(addition.Effect)?.Who is not Affected.Each group
                || group != TurnChangeRows.Of(basis.Effect)?.Who)) return null;

        var whole = wording != KickedWording.Extra ? Instead(basis, addition, expanded.ReusesTargets)
            : expanded.ReusesTargets || expanded.SharesGroup
                ? Sentences(basis.Targets, basis.Effect, addition.Effect, shareGroup: expanded.SharesGroup)
            : expanded.AnotherTarget ? Another(face, basis, addition)
            : leading ? Both(face, kicked, printed)
            : Both(face, printed, kicked);
        return whole is null ? null : (new SpellDef(basis.Targets, basis.Effect, whole, wording), self);
    }

    // The kicked form can choose zero or any number of objects for the same change (CR 601.2c).
    private static (LineReading Reading, SpellDef Spell)? ReadWideTurnChange(
        string words, CardEntity face, KickedWording wording, SpellDef basis)
    {
        const string wide = "any number of target ";
        if (wording == KickedWording.Extra || !words.StartsWith(wide, StringComparison.Ordinal)
            || basis.Targets is not [{ Min: 1, Max: 1 } original] || TurnChangeRows.Of(basis.Effect) is null)
            return null;
        var session = Grammar.Engine.Start(face);
        var effect = TurnChangeRows.Read(new Phrase(words, face), session);
        if (effect is not EffectDef.GrantKeywords || session.Targets is not [{ Min: 0, Max: int.MaxValue } target]
            || target.Filter != original.Filter) return null;
        return (new LineReading("turn-change", ""), new SpellDef(Seq.Of(target), effect));
    }

    // A shortened replacement can replace the last instruction without undoing the earlier instructions
    // about the same target (CR 608.2c). Match the replaced instruction in the existing sequence.
    private static SpellDef? Instead(SpellDef basis, SpellDef replacement, bool reusesTargets)
    {
        if (!reusesTargets || basis.Effect is not EffectDef.Instructions ordered) return replacement;
        if (ordered.Steps[^1].GetType() != replacement.Effect.GetType()) return null;
        var effect = new EffectDef.Instructions(new Seq<EffectDef>(ordered.Steps.SkipLast(1).Append(replacement.Effect)))
        {
            Joins = ordered.Joins,
            Subjects = ordered.Subjects,
        };
        return new SpellDef(basis.Targets, effect);
    }

    private static SpellDef? Another(CardEntity face, SpellDef basis, SpellDef rider)
    {
        if (basis.Targets is not [var first] || rider.Targets is not [var next] || next.Rules.NotItsSource) return null;
        var grammar = Grammar.Engine.Start(face);
        grammar.DeclareTarget(first);
        var effect = JoinedTargets.Append(rider.Effect,
            next with { Description = "another " + next.Description, Rules = next.Rules with { NotItsSource = true } }, grammar);
        return effect is not null && JoinedTargets.BindOther(grammar, 1)
            ? Sentences(new Seq<TargetSpec>(grammar.Targets), basis.Effect, effect) : null;
    }

    private static SpellDef? Both(
        CardEntity face, (LineReading Reading, SpellDef Spell) printed, (LineReading Reading, SpellDef Spell) kicked)
    {
        var (first, extra) = (printed.Spell, kicked.Spell);
        if (extra.Targets.Count == 0) return Sentences(first.Targets, first.Effect, extra.Effect);
        if (first.Targets.Count == 0) return Sentences(extra.Targets, first.Effect, extra.Effect);
        return SpellParagraphs.Compose(face, [printed, kicked], DefinitionGenerator.Readers) is
            { Effect: EffectDef.Instructions { Steps: [var a, var b] } } composed
                ? Sentences(composed.Targets, a, b)
                : null;
    }

    private static SpellDef Sentences(Seq<TargetSpec> targets, EffectDef first, EffectDef next, bool shareGroup = false) =>
        new(targets, new EffectDef.Instructions(Seq.Of(first, next))
        {
            Joins = Seq.Of(shareGroup ? EffectDef.StepJoin.And : EffectDef.StepJoin.Sentence),
        });

    internal override bool Accepts(SpellDef spell) => spell.Kicked is not null;
}
