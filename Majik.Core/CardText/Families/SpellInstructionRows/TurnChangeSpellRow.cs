using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Permanents you control gain hexproof and indestructible until end of turn.", "Until end of turn, up to two
/// target creatures each get +2/+0.": a change of <see cref="TurnChangeRows"/> about one group or one slot of targets,
/// fixed as the spell resolves (CR 608.2b, 611.2c, 613.1f, 613.4c, 514.2), a quoted ability among them. The effect readers
/// read the words; this row only claims them, and either place of "until end of turn".</summary>
internal sealed class TurnChangeSpellRow : SpellInstructionRow
{
    private const string Lasts = "until end of turn";
    private const string OpposingCreatures = "creatures your opponents control";
    private static readonly Affected.Each OpposingGroup = AffectedGroupFamily.ReadSweepGroup("all " + OpposingCreatures)!;

    // The most targets one slot is played with in games.
    private const int MostTargets = 10;

    internal override string Id => "turn-change";

    // What the row can't accept: "another target" says which object is excluded and a spell has none, opponents' groups,
    // unbound X sizes, and the other things that are gained. The words of a quoted ability are its own reader's.
    private static readonly string[] Refused =
        ["nother ", "opponent", "gain control", " base power"];

    // Every family is asked about every line, so a paragraph the row can't accept is turned down before it is read: it is
    // one sentence that ends or starts with the duration.
    internal override bool Candidate(string paragraph)
    {
        var sentence = paragraph.AsSpan().TrimEnd('.');
        // What stands before the quote and after it.
        var outside = sentence;
        var quote = sentence.IndexOf('"');
        if (quote >= 0)
        {
            var close = sentence.LastIndexOf('"');
            outside = close > quote ? string.Concat(sentence[..quote], sentence[(close + 1)..]) : sentence;
        }

        if (outside.Contains(". ", StringComparison.Ordinal)
            || !sentence.EndsWith(" " + Lasts, StringComparison.Ordinal)
            && !sentence.StartsWith("Until end of turn, ", StringComparison.Ordinal)
            && !CountedTurnChangeFamily.Candidate(sentence)
            || !paragraph.Contains(" get", StringComparison.Ordinal) && !paragraph.Contains(" gain", StringComparison.Ordinal))
            return false;
        foreach (var words in Refused)
            if (outside.Contains(words, StringComparison.Ordinal)) return false;
        return true;
    }

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.AsStep && words.Text.StartsWith(OpposingCreatures + " get -", StringComparison.Ordinal)
            ? PumpEffectFamily.ReadSweep(words with { Text = "all " + words.Text }, grammar)
                is { Power.Printed: < 0, Toughness.Printed: < 0 } shrink ? shrink : null
            : TurnChangeRows.Read(words, grammar, anySlot: words.AsStep) is { } effect && TurnChangeRows.Of(effect, anySlot: words.AsStep) is { Who: Affected.Target or Affected.Each }
            ? effect
            : words.Text.Contains("-X/-X", StringComparison.Ordinal) ? ReadShrinkByX(words, grammar) : null;

    // CR 107.3a, 611.2c: a group shrunk by the X announced for the spell. Only a spell announces one for the whole group,
    // so the closed list of TurnChangeRows, which every frame asks, does not hold it.
    private static EffectDef? ReadShrinkByX(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.ModifyPt>(NodeKind.Effect, words) is { } pump && IsShrinkByX(pump) ? pump : null;

    private static bool IsShrinkByX(EffectDef effect) => effect is EffectDef.ModifyPt
    {
        Who: Affected.Each { SourceReference: null },
        Power.XMultiplier: -1,
        Toughness.XMultiplier: -1,
    } pump && pump.Duration == DurationDef.UntilEndOfTurn;

    internal override bool Accepts(SpellDef spell) =>
        spell.Targets.Count == 0 && (IsShrinkByX(spell.Effect) || IsOpposingShrink(spell.Effect))
        || TurnChangeRows.Of(spell.Effect) is { } change
        && (spell.Effect is not EffectDef.WhereX boundAmount || ObjectAmountWords.Print(boundAmount.Amount) is null
            || boundAmount.Amount is QuantityDef.TargetPower or QuantityDef.TargetPermanentManaValue or QuantityDef.SacrificedPower)
        // The two parts of one sentence print the duration in one place.
        && Parts(spell.Effect is EffectDef.WhereX bound ? bound.Then : spell.Effect)
            .Select(part => part.DurationFirst).Distinct().Count() == 1
        && (change.Who is Affected.Each { SourceReference: null } && spell.Targets.Count == 0
            || change.Who is Affected.Target
            && spell.Targets is [{ Max: <= MostTargets, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } }]);

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is EffectDef.ModifyPt shrink && IsOpposingShrink(shrink))
            return PumpEffectFamily.Print(shrink, Grammar.Engine.Start(), OpposingCreatures);
        if (spell.Effect is not EffectDef.WhereX { AmountPlacement: not null }
            && !TurnChangeRows.DurationFirst(spell.Effect)) return null;
        var session = Grammar.Engine.Start();
        session.UseTargets([.. spell.Targets]);
        return TurnChangeRows.RenderWithLeadingDuration(spell.Effect, session);
    }

    private static bool IsOpposingShrink(EffectDef effect) =>
        effect is EffectDef.ModifyPt { Power.Printed: < 0, Toughness.Printed: < 0 } pump
            && pump.Who == OpposingGroup && pump.Duration == DurationDef.UntilEndOfTurn;

    private static IEnumerable<IPrintsDurationFirst> Parts(EffectDef effect) =>
        (effect is EffectDef.Sequence sequence ? sequence.Steps.AsEnumerable() : [effect]).OfType<IPrintsDurationFirst>();

}
