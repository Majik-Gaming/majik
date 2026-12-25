using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw three cards. Then discard two cards unless you discard an artifact card." and "Target player draws three
/// cards. Then that player discards two cards unless they discard a land card.": the two sentences are one instruction, so
/// neither can be read without the other. The player draws, then discards from the hand they then hold (CR 121.2, 608.2c),
/// or one card of the kind instead (CR 608.2d, 701.9a).</summary>
internal sealed class DrawDiscardUnlessSpellRow : SpellInstructionRow
{
    private const string Draws = "draw ";
    private const string Discards = ". Then discard ";
    private const string Unless = " unless you discard ";
    private const string TargetDraws = "target player draws ";
    private const string ThatDiscards = ". Then that player discards ";
    private const string TheyUnless = " unless they discard ";

    internal override string Id => "draw-discard-unless";

    internal override bool Candidate(string paragraph) =>
        (paragraph.StartsWith("Draw ", StringComparison.Ordinal) || paragraph.StartsWith("Target player draws ", StringComparison.Ordinal))
        && paragraph.Contains(" unless ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var targeted = text.StartsWith(TargetDraws, StringComparison.Ordinal);
        var (before, between, unless) = targeted ? (TargetDraws, ThatDiscards, TheyUnless) : (Draws, Discards, Unless);
        var at = text.IndexOf(between, StringComparison.Ordinal);
        if (at < before.Length || !text.StartsWith(before, StringComparison.Ordinal)
            || DrawnCards.Read(text.AsSpan(before.Length, at - before.Length)) is not { } drawn
            || DiscardUnlessWords.Read(text.AsSpan(at + between.Length), unless) is not var (count, kind)) return null;
        return targeted
            ? Of(grammar.DeclareTarget(TargetSpec.Player()), drawn, count, kind)
            : Of(drawn, count, kind);
    }

    private static EffectDef Of(QuantityDef drawn, int count, ObjectFilter kind) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.Draw(drawn), new EffectDef.Discard(count) { UnlessKind = kind }));

    private static EffectDef Of(int slot, QuantityDef drawn, int count, ObjectFilter kind) =>
        new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.PlayersDraw(new Drawers.Target(slot), drawn),
            new EffectDef.PlayersDiscard(new Drawers.Target(slot), count, kind)));

    // The paragraph the spell prints as, or null when it is not one of the row's two.
    private static string? Written(SpellDef spell) => spell switch
    {
        { Targets.Count: 0, Effect: EffectDef.Sequence { Steps: [EffectDef.Draw draw, EffectDef.Discard discard] } }
            when discard.UnlessKind is { } kind && spell.Effect == Of(draw.Count, discard.Count, kind)
            && DrawnCards.Words(draw.Count) is { } drawn
            && DiscardUnlessWords.Words(discard.Count, kind, Unless) is { } rest => Draws + drawn + Discards + rest,
        { Targets: [var target], Effect: EffectDef.Sequence { Steps: [EffectDef.PlayersDraw draw, EffectDef.PlayersDiscard discard] } }
            when target == TargetSpec.Player() && discard.UnlessKind is { } kind
            && spell.Effect == Of(0, draw.Count, discard.Count, kind) && DrawnCards.Words(draw.Count) is { } drawn
            && DiscardUnlessWords.Words(discard.Count, kind, TheyUnless) is { } rest => TargetDraws + drawn + ThatDiscards + rest,
        _ => null,
    };

    internal override bool Accepts(SpellDef spell) => Written(spell) is not null;

    internal override string Render(SpellDef spell) => Written(spell)!;
}
