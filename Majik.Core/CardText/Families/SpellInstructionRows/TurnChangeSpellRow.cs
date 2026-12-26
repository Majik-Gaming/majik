using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Permanents you control gain hexproof and indestructible until end of turn.", "Until end of turn, up to two
/// target creatures each get +2/+0.": a change of <see cref="TurnChangeRows"/> about one group or one slot of targets,
/// fixed as the spell resolves (CR 608.2b, 611.2c, 613.1f, 613.4c, 514.2). The effect readers read the words; this row only
/// claims them, and either place of "until end of turn".</summary>
internal sealed class TurnChangeSpellRow : SpellInstructionRow
{
    private const string Lasts = "until end of turn";
    private const string Leading = Lasts + ", ";

    // The most targets one slot is played with in games.
    private const int MostTargets = 10;

    internal override string Id => "turn-change";

    // What the row can't accept: "another target" says which object is excluded and a spell has none, opponents' groups,
    // quoted abilities, counted or X sizes, and the other things that are gained.
    private static readonly string[] Refused =
        ["nother ", "opponent", "\"", " for each ", "+X", "-X", "gain control", " life", " base power"];

    // Every family is asked about every line, so a paragraph the row can't accept is turned down before it is read: it is
    // one sentence that ends or starts with the duration.
    internal override bool Candidate(string paragraph)
    {
        var sentence = paragraph.AsSpan().TrimEnd('.');
        if (sentence.Contains(". ", StringComparison.Ordinal)
            || !sentence.EndsWith(" " + Lasts, StringComparison.Ordinal)
            && !sentence.StartsWith("Until end of turn, ", StringComparison.Ordinal)
            || !paragraph.Contains(" get", StringComparison.Ordinal) && !paragraph.Contains(" gain", StringComparison.Ordinal))
            return false;
        foreach (var words in Refused)
            if (sentence.Contains(words, StringComparison.Ordinal)) return false;
        return true;
    }

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var first = words.Text.StartsWith(Leading, StringComparison.Ordinal);
        var phrase = first ? words with { Text = $"{words.Text[Leading.Length..]} {Lasts}" } : words;
        var gets = phrase.Text.Contains(" get", StringComparison.Ordinal);
        EffectDef? effect = !gets ? grammar.Read<EffectDef.GrantKeywords>(NodeKind.Effect, phrase)
            : phrase.Text.Contains(" gain", StringComparison.Ordinal) ? grammar.Read<EffectDef.Sequence>(NodeKind.Effect, phrase)
            : grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect, phrase);
        if (effect is null || TurnChangeRows.Of(effect) is not { Who: Affected.Target or Affected.Each }) return null;
        return first ? Placed(effect, first: true) : effect;
    }

    internal override bool Accepts(SpellDef spell) =>
        TurnChangeRows.Of(spell.Effect) is { } change
        // The two parts of one sentence print the duration in one place.
        && Parts(spell.Effect).Select(part => part.DurationFirst).Distinct().Count() == 1
        && (change.Who is Affected.Each { SourceReference: null } && spell.Targets.Count == 0
            || change.Who is Affected.Target
            && spell.Targets is [{ Max: <= MostTargets, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } }]);

    internal override string? Render(SpellDef spell)
    {
        if (!IsFirst(spell.Effect)) return null;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        var last = session.Render(NodeKind.Effect, Placed(spell.Effect, first: false));
        return last.EndsWith(" " + Lasts, StringComparison.Ordinal) ? Leading + last[..^(Lasts.Length + 1)] : null;
    }

    private static IEnumerable<IPrintsDurationFirst> Parts(EffectDef effect) =>
        (effect is EffectDef.Sequence sequence ? sequence.Steps.AsEnumerable() : [effect]).OfType<IPrintsDurationFirst>();

    private static bool IsFirst(EffectDef effect) => Parts(effect).Any(part => part.DurationFirst);

    private static EffectDef Placed(EffectDef effect, bool first) =>
        effect is EffectDef.Sequence sequence
            ? new EffectDef.Sequence(Seq.Of<EffectDef>([.. sequence.Steps.Select(step => Placed(step, first))]))
            : effect is IPrintsDurationFirst part ? part.Printing(first) : effect;
}
