using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [an object does something], [effect]" (CR 603.2): the one proof of the watched events, with two closed lists, the
/// triggers and the effects. A frame is proved when both have a row and the effect needs no "it" for the object of the event:
/// draw one to three cards, "you may draw a card", gain life, put +1/+1 counters on the source, and the source getting
/// +N/+N, gaining keywords, or both, until end of turn. Token, joined and removal effects are other items'.
/// </summary>
internal sealed class WatchedEventPartition : TriggeredLinePartition
{
    internal const string Name = "watched-event";
    private const string MayWords = "you may ";

    internal override string Id => Name;

    /// <summary>The trigger rows: single deaths (CR 700.4).</summary>
    internal static bool Watches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectLeaves { To: DepartureEvent.Dies, OneOrMore: false };

    internal override bool Owns(TriggeredAbilityDef frame) =>
        Watches(frame.When) && frame.Effect is EffectDef.Draw or EffectDef.GainLife or EffectDef.PutCounters
            or EffectDef.ModifyPt or EffectDef.GrantKeywords
            or EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) =>
        frame is { Targets.Count: 0, If: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield }
        && Watches(frame.When)
        && (frame.Optional
            ? frame.Effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } }
            : IsRow(frame.Effect));

    private static bool IsRow(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } }
            or EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } }
        || effect is EffectDef.PutCounters { Who: Affected.ThisObject self, Count: > 0 } put
            && put.Counter == CounterType.PlusOnePlusOne && IsSource(self)
        || effect is EffectDef.ModifyPt pump && IsPump(pump)
        || effect is EffectDef.GrantKeywords grant && IsGrant(grant)
        || effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt first, EffectDef.GrantKeywords then] }
            && IsPump(first) && IsGrant(then) && first.Who == then.Who;

    // "It" would be the permanent that died, whose card in the graveyard no effect here acts on (CR 400.7).
    private static bool IsSource(Affected.ThisObject who) =>
        !string.Equals(who.PrintedReference, "it", StringComparison.OrdinalIgnoreCase);

    private static bool IsPump(EffectDef.ModifyPt pump) =>
        pump is { Who: Affected.ThisObject self, Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed }
        && IsSource(self) && pump.Duration == DurationDef.UntilEndOfTurn;

    private static bool IsGrant(EffectDef.GrantKeywords grant) =>
        grant.Who is Affected.ThisObject self && IsSource(self) && grant.Duration == DurationDef.UntilEndOfTurn;

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session session, TriggerDef trigger, string effect, string? word)
    {
        var optional = effect.StartsWith(MayWords, StringComparison.Ordinal);
        var words = optional ? effect[MayWords.Length..] : effect;
        var read = session.Read<EffectDef>(NodeKind.Effect, new Phrase(words, phrase.Card, trigger.Referent))
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(SliceInfo.Sentence(words), phrase.Card, trigger.Referent));
        if (read is null || session.Targets.Count != 0) return null;
        var frame = new TriggeredAbilityDef(trigger, read) { Word = word, Optional = optional };
        return Matches(frame) ? (frame, []) : null;
    }
}
