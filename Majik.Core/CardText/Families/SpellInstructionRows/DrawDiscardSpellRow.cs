using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The controller or one target player draws, then discards from the resulting hand
/// (CR 107.3a, 121.2, 608.2c, 701.9a).</summary>
internal sealed class DrawDiscardSpellRow : SpellInstructionRow
{
    private const string Before = "draw ";
    private const string Between = ", then discard ";
    private const string TargetDraws = "target player draws ";
    private const string TargetDiscards = ", then discards ";
    private const string AnnouncedX = "X cards";

    internal override string Id => "draw-discard";

    internal override bool Candidate(string paragraph) =>
        (paragraph.StartsWith("Draw ", StringComparison.Ordinal) && paragraph.Contains(Between, StringComparison.Ordinal))
        || (paragraph.StartsWith("Target player draws ", StringComparison.Ordinal)
            && paragraph.Contains(TargetDiscards, StringComparison.Ordinal));

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var targeted = text.StartsWith(TargetDraws, StringComparison.Ordinal);
        var (before, between) = targeted ? (TargetDraws, TargetDiscards) : (Before, Between);
        var at = text.IndexOf(between, StringComparison.Ordinal);
        if (at < before.Length || !text.StartsWith(before, StringComparison.Ordinal)
            || CardCount.Read(text.AsSpan(at + between.Length)) is not { } discarded) return null;

        var cards = text.AsSpan(before.Length, at - before.Length);
        if (!targeted && cards is AnnouncedX) return Of(QuantityDef.AnnouncedX, discarded);
        if (CardCount.Read(cards) is not { } count) return null;
        var drawn = new QuantityDef.Fixed(count);
        return targeted ? Of(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), drawn, discarded)
            : Of(drawn, discarded);
    }

    private static EffectDef Of(QuantityDef drawn, int discarded) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.Draw(drawn), new EffectDef.Discard(discarded)));

    private static EffectDef Of(Drawers.Target who, QuantityDef.Fixed drawn, int discarded) =>
        new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.PlayersDraw(who, drawn), new EffectDef.PlayersDiscard(who, discarded)));

    private static string? Drawn(QuantityDef count) =>
        count == QuantityDef.AnnouncedX ? AnnouncedX
        : count is QuantityDef.Fixed fixedCount ? CardCount.Words(fixedCount.Value) : null;

    private static (bool Targeted, string Drawn, string Discarded)? WordsOf(SpellDef spell) => spell switch
    {
        { Targets.Count: 0, Effect: EffectDef.Sequence { Steps: [EffectDef.Draw draw, EffectDef.Discard discard] } }
            when spell.Effect == Of(draw.Count, discard.Count)
            && Drawn(draw.Count) is { } drawn && CardCount.Words(discard.Count) is { } discarded =>
                (false, drawn, discarded),
        { Targets: [var target], Effect: EffectDef.Sequence
            { Steps: [EffectDef.PlayersDraw { Count: QuantityDef.Fixed count } draw, EffectDef.PlayersDiscard discard] } }
            when target == TargetSpec.Player()
            && spell.Effect == Of(new Drawers.Target(0), count, discard.Count)
            && CardCount.Words(count.Value) is { } drawn && CardCount.Words(discard.Count) is { } discarded =>
                (true, drawn, discarded),
        _ => null,
    };

    internal override bool Accepts(SpellDef spell) => WordsOf(spell) is not null;

    internal override string Render(SpellDef spell)
    {
        var (targeted, drawn, discarded) = WordsOf(spell)!.Value;
        return targeted ? TargetDraws + drawn + TargetDiscards + discarded : Before + drawn + Between + discarded;
    }
}
