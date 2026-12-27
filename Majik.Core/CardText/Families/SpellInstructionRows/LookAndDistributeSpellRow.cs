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
        Start + "three" + Hand + BottomRest + ChosenOrder => TakeOne(3, ChosenBottom),
        Start + "four" + Hand + BottomRest + ChosenOrder => TakeOne(4, ChosenBottom),
        Start + "four" + Hand + BottomRest + RandomOrder => TakeOne(4, RandomBottom),
        _ => null,
    };

    private static EffectDef.LookAndDistribute TakeOne(int count, EffectDef.LookRemainder remainder) =>
        new(count, Seq.Of(EffectDef.LookDestination.Hand)) { Remainder = remainder };

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.LookAndDistribute distribution } && WordsFor(distribution) is not null;

    internal override string? Render(SpellDef spell) => WordsFor((EffectDef.LookAndDistribute)spell.Effect);

    internal override string Canonical(string words) => words.Replace(Other, Hand, StringComparison.Ordinal);

    private static string? WordsFor(EffectDef.LookAndDistribute distribution) =>
        (distribution.Count, distribution.Destinations, distribution.Remainder) switch
        {
            (2, [EffectDef.LookDestination.Hand, Bottom], Stay) => Start + "two" + Hand + BottomPair,
            (3, [EffectDef.LookDestination.Hand, Graveyard, Bottom], Stay) =>
                Start + "three" + Hand + GraveyardSecond + BottomThird,
            (3, [EffectDef.LookDestination.Hand, Top, Bottom], Stay) =>
                Start + "three" + Hand + TopSecond + BottomThird,
            (3, [EffectDef.LookDestination.Hand, Bottom, ExileForPlay], Stay) =>
                Start + "three" + Hand + BottomThenExile,
            (3, [EffectDef.LookDestination.Hand], ChosenBottom) => Start + "three" + Hand + BottomRest + ChosenOrder,
            (4, [EffectDef.LookDestination.Hand], ChosenBottom) => Start + "four" + Hand + BottomRest + ChosenOrder,
            (4, [EffectDef.LookDestination.Hand], RandomBottom) => Start + "four" + Hand + BottomRest + RandomOrder,
            _ => null,
        };
}
