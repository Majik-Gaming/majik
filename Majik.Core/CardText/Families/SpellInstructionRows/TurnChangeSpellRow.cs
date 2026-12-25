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

    internal override bool Candidate(string paragraph) =>
        (paragraph.Contains(" " + Lasts, StringComparison.Ordinal)
            || paragraph.StartsWith("Until end of turn, ", StringComparison.Ordinal))
        && (paragraph.Contains(" get", StringComparison.Ordinal) || paragraph.Contains(" gain", StringComparison.Ordinal));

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
        TurnChangeRows.Of(spell.Effect) is { } change && Uniform(spell.Effect)
        && change.Who switch
        {
            Affected.Each { SourceReference: null } => spell.Targets.Count == 0,
            Affected.Target => spell.Targets is
                [{ Max: <= MostTargets, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } }],
            _ => false,
        };

    internal override string? Render(SpellDef spell)
    {
        if (!IsFirst(spell.Effect)) return null;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        var last = session.Render(NodeKind.Effect, Placed(spell.Effect, first: false));
        return last.EndsWith(" " + Lasts, StringComparison.Ordinal) ? Leading + last[..^(Lasts.Length + 1)] : null;
    }

    private static bool IsFirst(EffectDef effect) => effect switch
    {
        EffectDef.ModifyPt pump => pump.DurationFirst,
        EffectDef.GrantKeywords grant => grant.DurationFirst,
        EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, ..] } => pump.DurationFirst,
        _ => false,
    };

    // The two parts of one sentence print the duration in one place.
    private static bool Uniform(EffectDef effect) =>
        effect is not EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, EffectDef.GrantKeywords grant] }
        || pump.DurationFirst == grant.DurationFirst;

    private static EffectDef Placed(EffectDef effect, bool first) => effect switch
    {
        EffectDef.ModifyPt pump => new EffectDef.ModifyPt(pump.Who, pump.Power, pump.Toughness, pump.Duration) { DurationFirst = first },
        EffectDef.GrantKeywords grant => new EffectDef.GrantKeywords(grant.Who, grant.Keywords, grant.Duration) { DurationFirst = first },
        EffectDef.Sequence sequence => new EffectDef.Sequence(Seq.Of<EffectDef>([.. sequence.Steps.Select(step => Placed(step, first))])),
        _ => effect,
    };
}
