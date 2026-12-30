using Majik.Core.Definitions;
using static Majik.Core.Definitions.EffectDef.LookDestination;
using static Majik.Core.Definitions.EffectDef.LookRemainder;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Fixed own-library looks followed by mandatory assignments to distinct destinations (CR 608.2c, 701.20e).</summary>
internal sealed class LookAndDistributeSpellRow : SpellInstructionRow
{
    private const string Start = "look at the top ";
    private const string Hand = " cards of your library. Put one of them into your hand";
    private const string Other = " cards of your library. Put one of those cards into your hand";
    private const string BottomPair = " and the other on the bottom of your library";
    private const string BottomThird = ", and one on the bottom of your library";
    private const string GraveyardSecond = ", one into your graveyard";
    private const string TopSecond = ", one on top of your library";
    private const string OfLibrary = " of your library. Put ";
    private const string ToHand = " of them into your hand";
    private const string BottomRest = " and the rest on the bottom of your library";
    private const string ChosenOrder = " in any order";
    private const string RandomOrder = " in a random order";
    private const string BottomThenExile =
        ", put one of them on the bottom of your library, and exile one of them. You may play the exiled card this turn";

    internal override string Id => "look-and-distribute";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Look at the top ", StringComparison.Ordinal) &&
        paragraph.Contains(" on the bottom of your library", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        !words.Text.StartsWith(Start, StringComparison.Ordinal) ? null : Canonical(words.Text) switch
    {
        Start + "two" + Hand + BottomPair => new EffectDef.LookAndDistribute(2, Seq.Of(
            EffectDef.LookDestination.Hand, Bottom)),
        Start + "three" + Hand + GraveyardSecond + BottomThird => new EffectDef.LookAndDistribute(3, Seq.Of(
            EffectDef.LookDestination.Hand, Graveyard, Bottom)),
        Start + "three" + Hand + TopSecond + BottomThird => new EffectDef.LookAndDistribute(3, Seq.Of(
            EffectDef.LookDestination.Hand, Top, Bottom)),
        Start + "three" + Hand + BottomThenExile => new EffectDef.LookAndDistribute(3, Seq.Of(
            EffectDef.LookDestination.Hand, Bottom, ExileForPlay)),
        var phrase => ReadBottomRest(phrase),
    };

    private static EffectDef.LookAndDistribute? ReadBottomRest(string phrase)
    {
        var rest = phrase.AsSpan(Start.Length);
        var split = rest.IndexOf(OfLibrary, StringComparison.Ordinal);
        if (split < 0 || CardCount.Read(rest[..split], extended: true) is not { } count) return null;
        rest = rest[(split + OfLibrary.Length)..];
        var hand = rest.IndexOf(ToHand, StringComparison.Ordinal);
        if (hand < 0) return null;
        var picks = rest[..hand] is "one" ? 1 : CardCount.Read(string.Concat(rest[..hand], " cards"), extended: true);
        if (picks is not { } take || take >= count) return null;
        var suffix = rest[(hand + ToHand.Length)..];
        var remainder = suffix is BottomRest + ChosenOrder ? ChosenBottom
            : suffix is BottomRest + RandomOrder ? RandomBottom : Stay;
        return remainder == Stay ? null : new(count, new Seq<EffectDef.LookDestination>(Enumerable.Repeat(HandDestination, take)))
            { Remainder = remainder };
    }

    private const EffectDef.LookDestination HandDestination = EffectDef.LookDestination.Hand;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.LookAndDistribute distribution } && WordsFor(distribution) is not null;

    internal override string? Render(SpellDef spell) => WordsFor((EffectDef.LookAndDistribute)spell.Effect);

    internal override string Canonical(string words) => words.Replace(Other, Hand, StringComparison.Ordinal);

    private static string? WordsFor(EffectDef.LookAndDistribute distribution) =>
        distribution.MayDecline ? null
        : (distribution.Count, distribution.Destinations, distribution.Remainder) switch
        {
            (2, [EffectDef.LookDestination.Hand, Bottom], Stay) => Start + "two" + Hand + BottomPair,
            (3, [EffectDef.LookDestination.Hand, Graveyard, Bottom], Stay) =>
                Start + "three" + Hand + GraveyardSecond + BottomThird,
            (3, [EffectDef.LookDestination.Hand, Top, Bottom], Stay) =>
                Start + "three" + Hand + TopSecond + BottomThird,
            (3, [EffectDef.LookDestination.Hand, Bottom, ExileForPlay], Stay) =>
                Start + "three" + Hand + BottomThenExile,
            var (count, destinations, order) when (order is ChosenBottom or RandomBottom)
                && destinations.Count > 0 && destinations.Count < count && destinations.All(pick => pick == HandDestination)
                && CardCount.Words(count, extended: true) is { } looked
                && CardCount.Words(destinations.Count, extended: true) is { } kept
                => Start + looked + OfLibrary + (destinations.Count == 1 ? "one" : kept[..^" cards".Length])
                    + ToHand + BottomRest + (order == ChosenBottom ? ChosenOrder : RandomOrder),
            _ => null,
        };
}
