using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The controller, a target or every player draws, then discards from the resulting hand
/// (CR 107.3a, 121.2, 608.2c, 701.9a).</summary>
internal sealed class DrawDiscardSpellRow : SpellInstructionRow
{
    private const string Before = "draw ";
    private const string Between = ", then discard ";
    private const string TargetDraws = "target player draws ";
    private const string EachDraws = "each player draws ";
    private const string TargetDiscards = ", then discards ";
    private const string AnnouncedX = "X cards";

    internal override string Id => "draw-discard";

    internal override bool Candidate(string paragraph) =>
        (paragraph.StartsWith("Draw ", StringComparison.Ordinal) && paragraph.Contains(Between, StringComparison.Ordinal))
        || ((paragraph.StartsWith("Target player draws ", StringComparison.Ordinal)
                || paragraph.StartsWith("Each player draws ", StringComparison.Ordinal))
            && paragraph.Contains(TargetDiscards, StringComparison.Ordinal));

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var targeted = text.StartsWith(TargetDraws, StringComparison.Ordinal);
        var everyone = text.StartsWith(EachDraws, StringComparison.Ordinal);
        var (before, between) = targeted ? (TargetDraws, TargetDiscards)
            : everyone ? (EachDraws, TargetDiscards) : (Before, Between);
        var at = text.IndexOf(between, StringComparison.Ordinal);
        if (at < before.Length || !text.StartsWith(before, StringComparison.Ordinal)) return null;

        var cards = text.AsSpan(before.Length, at - before.Length);
        var discardWords = text.AsSpan(at + between.Length);
        if (!targeted)
        {
            Drawers who = everyone ? new Drawers.Each(DamagedPlayers.Each) : new Drawers.You();
            if (PlayersDiscardRow.ReadCards(discardWords, who) is { Amount: DiscardAmount.Fixed } discard
                && CardCount.Read(cards) is { } draws)
                return DrawAndDiscard(discard, draws);
            if (everyone) return null;
        }
        if (CardCount.Read(discardWords) is not { } discarded) return null;
        if (!targeted && cards is AnnouncedX) return Of(QuantityDef.AnnouncedX, discarded);
        if (CardCount.Read(cards) is not { } count) return null;
        var drawn = new QuantityDef.Fixed(count);
        return targeted ? Of(new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())), drawn, discarded)
            : Of(drawn, discarded);
    }

    private static EffectDef DrawAndDiscard(EffectDef.PlayersDiscard discard, int draws) =>
        new EffectDef.Sequence(Seq.Of(discard.Who is Drawers.Each
            ? (EffectDef)new EffectDef.PlayersDraw(discard.Who, QuantityDef.Of(draws))
            : new EffectDef.Draw(QuantityDef.Of(draws)), discard));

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

    private static string? NewWords(SpellDef spell)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.Sequence
            { Steps: [var draw, EffectDef.PlayersDiscard
                { Who: Drawers.You or Drawers.Each, Amount: DiscardAmount.Fixed, UnlessKind: null } discard] } }) return null;
        var drawn = draw switch
        {
            EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed count } => count.Value,
            EffectDef.Draw { Count: QuantityDef.Fixed count } when discard.AtRandom => count.Value,
            _ => 0,
        };
        if (CardCount.Words(drawn) is not { } draws || CardCount.Words(discard.Count) is not { } discards
            || spell.Effect != DrawAndDiscard(discard, drawn)) return null;
        var (head, join) = discard.Who is Drawers.Each ? (EachDraws, TargetDiscards) : (Before, Between);
        return head + draws + join + discards + (discard.AtRandom ? " at random" : "");
    }

    internal override bool Accepts(SpellDef spell) => WordsOf(spell) is not null || NewWords(spell) is not null;

    internal override string Render(SpellDef spell)
    {
        if (NewWords(spell) is { } joined) return joined;
        var (targeted, drawn, discarded) = WordsOf(spell)!.Value;
        return targeted ? TargetDraws + drawn + TargetDiscards + discarded : Before + drawn + Between + discarded;
    }
}
