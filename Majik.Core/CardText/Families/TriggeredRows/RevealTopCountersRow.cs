using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Reveal every top card, draw in turn order, and put counters on the source from that reveal.
/// The position of the draw is part of the instruction (CR 101.4, 121.2c, 608.2c, 701.20).</summary>
internal sealed class RevealTopCountersRow : TriggerInstructionRow
{
    private const string DrawFirst = ", then draws a card. ";
    private const string CountWords = "For each nonland card revealed this way, put a +1/+1 counter on ";
    private const string DrawLast = ". Then each player draws a card";

    internal override string Id => "reveal-top-counters";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SourcePermanent;
    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.RevealTopBatch { Then: EffectDef.Sequence sequence }
        && sequence.Steps.Any(step => step is EffectDef.PutCountedCounters
            { Count: QuantityDef.RevealedTopCount });

    internal override bool Matches(EffectDef effect) => ReadSteps(effect) is not null;
    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text.AsSpan();
        var revealLength = EffectDef.RevealTopBatch.Words.Length;
        if (text.Length <= revealLength) return null;
        var rest = text[revealLength..];
        var drawFirst = rest.StartsWith(DrawFirst, StringComparison.Ordinal);
        if (drawFirst)
            rest = rest[DrawFirst.Length..];
        else if (rest.StartsWith(". ", StringComparison.Ordinal) && rest.EndsWith(DrawLast, StringComparison.Ordinal))
            rest = rest[2..^DrawLast.Length];
        else
            return null;

        if (!rest.StartsWith(CountWords, StringComparison.Ordinal)) return null;
        var self = rest[CountWords.Length..].ToString();
        if (!SelfReference.IsWholeReference(self, phrase.Card)) return null;

        var draw = new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), QuantityDef.Of(1));
        var put = new EffectDef.PutCountedCounters(new Affected.ThisObject(self), CounterType.PlusOnePlusOne,
            new QuantityDef.RevealedTopCount(RevealedTopFilter.Nonland));
        return EffectDef.RevealTopBatch.Read(text[..revealLength],
            new EffectDef.Sequence(drawFirst ? Seq.Of<EffectDef>(draw, put) : Seq.Of<EffectDef>(put, draw)));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (ReadSteps(effect) is not { } steps) return null;
        var reveal = "each" + EffectDef.RevealTopBatch.Words[4..];
        return steps.DrawFirst
            ? reveal + DrawFirst + CountWords + steps.Self
            : reveal + ". " + CountWords + steps.Self + DrawLast;
    }

    private static (bool DrawFirst, string Self)? ReadSteps(EffectDef effect)
    {
        if (effect is not EffectDef.RevealTopBatch { Then: EffectDef.Sequence { Steps.Count: 2 } sequence }
            || sequence.GetType() != typeof(EffectDef.Sequence)) return null;

        var drawFirst = sequence.Steps[0] is EffectDef.PlayersDraw;
        var draw = sequence.Steps[drawFirst ? 0 : 1];
        var put = sequence.Steps[drawFirst ? 1 : 0];
        return draw is EffectDef.PlayersDraw
            {
                Who: Drawers.Each { Group: DamagedPlayers.Each }, Count: QuantityDef.Fixed { Value: 1 }, CountedByDrawer: false,
            }
            && put is EffectDef.PutCountedCounters
            {
                Who: Affected.ThisObject { PrintedReference: { Length: > 0 } self },
                Counter: var counter,
                Count: QuantityDef.RevealedTopCount { Filter: RevealedTopFilter.Nonland },
            }
                && counter == CounterType.PlusOnePlusOne
            ? (drawFirst, self) : null;
    }
}

