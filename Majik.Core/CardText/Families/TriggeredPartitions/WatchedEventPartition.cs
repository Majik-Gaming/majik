using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Whenever [an object does something], [effect]" (CR 603.2): the one product of watched events and instructions, with two
/// closed lists, the events (<see cref="Watches"/>) and the instructions (<see cref="IsRow"/>). Any event of the first list
/// takes any row of the second, and a new event or instruction is one entry of its list with its games: a row sees only the
/// context the frame gives it (you, the source), and the event only decides when and for whom. The events are a departure
/// (CR 603.6c, 700.4) and an entry (CR 603.6a) of another object, one by one or once for those that move together
/// (CR 603.2c). No row says "it": the object of the event is no referent of any of them yet. A pair the older frame proof
/// (<see cref="TriggeredLineFamily.ProvedBefore"/>) or another partition proves stays there. Joined and targeted
/// instructions are other items'.
/// </summary>
internal sealed class WatchedEventPartition : TriggeredLinePartition
{
    internal const string Name = "watched-event";
    private const string MayWords = "you may ";

    internal override string Id => Name;

    /// <summary>The events. An entry spelled "When", and one that asks how the permanent entered, are not watched.</summary>
    internal static bool Watches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectLeaves or TriggerDef.ObjectEnters { SaysWhen: false, NotPutWithThisAbility: false };

    // A departure reserves every frame of a row's record, proved or not: it has no other owner. An entry has several, so
    // it is owned only where the row holds and nothing older proves the frame.
    internal override bool Owns(TriggeredAbilityDef frame) =>
        Watches(frame.When)
        && (frame.When is TriggerDef.ObjectLeaves ? IsRecordOfARow(frame.Effect) : IsRow(frame.Effect))
        && !TriggeredLineFamily.ProvedBefore(frame)
        && !All.Any(partition => partition != this && partition.Owns(frame));

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) =>
        frame is { Targets.Count: 0, If: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield }
        && Watches(frame.When)
        && (frame.Optional
            ? frame.Effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } }
            : IsRow(frame.Effect));

    private static bool IsRecordOfARow(EffectDef effect) =>
        effect is EffectDef.Draw or EffectDef.GainLife or EffectDef.LoseLife or EffectDef.PutCounters or EffectDef.ModifyPt
            or EffectDef.GrantKeywords or EffectDef.CreatePredefinedTokens or EffectDef.DealDamage
            or EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] };

    /// <summary>The instructions: draw one to three cards, gain or lose a fixed amount of life (you, or each opponent),
    /// damage to each opponent, one or two predefined tokens (investigate among them), +1/+1 counters on the source, and the
    /// source getting +N/+N, gaining keywords, or both, until end of turn. "You may" is read for drawing one card.</summary>
    internal static bool IsRow(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } }
            or EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } }
            or EffectDef.LoseLife { Who: LifeLosers.You or LifeLosers.EachOpponent, Amount: QuantityDef.Fixed { Value: > 0 } }
            or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 or 2 } }
        || FixedOpponentDamage.HasShape(effect)
            && effect is EffectDef.DealDamage damage && IsSource(damage.PrintedSource)
        || effect is EffectDef.PutCounters { Who: Affected.ThisObject self, Count: > 0 } put
            && put.Counter == CounterType.PlusOnePlusOne && IsSource(self.PrintedReference)
        || effect is EffectDef.ModifyPt pump && IsPump(pump)
        || effect is EffectDef.GrantKeywords grant && IsGrant(grant)
        || effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt first, EffectDef.GrantKeywords then] }
            && IsPump(first) && IsGrant(then) && first.Who == then.Who;

    // "It" would be the object of the event: the permanent that entered, or a card in the graveyard that no row acts on
    // (CR 400.7).
    private static bool IsSource(string? words) => !string.Equals(words, "it", StringComparison.OrdinalIgnoreCase);

    private static bool IsPump(EffectDef.ModifyPt pump) =>
        pump is { Who: Affected.ThisObject self, Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed }
        && IsSource(self.PrintedReference) && pump.Duration == DurationDef.UntilEndOfTurn;

    private static bool IsGrant(EffectDef.GrantKeywords grant) =>
        grant.Who is Affected.ThisObject self && IsSource(self.PrintedReference)
        && grant.Duration == DurationDef.UntilEndOfTurn;

    /// <summary>A row whose words no grammar read of a whole effect gives: damage to each opponent, and life lost, which is
    /// read only as a step. Null for any other words.</summary>
    internal static EffectDef? ReadOwnWords(Phrase phrase, Grammar.Session session) =>
        FixedOpponentDamage.Read(phrase)
        ?? (phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
                || phrase.Text.StartsWith("each opponent loses ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true })
            : (EffectDef?)null);

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session session, TriggerDef trigger, string effect, string? word)
    {
        var optional = effect.StartsWith(MayWords, StringComparison.Ordinal);
        var words = optional ? effect[MayWords.Length..] : effect;
        var read = ReadOwnWords(new Phrase(words, phrase.Card, trigger.Referent), session)
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(words, phrase.Card, trigger.Referent))
            ?? session.Read<EffectDef>(NodeKind.Effect, new Phrase(SliceInfo.Sentence(words), phrase.Card, trigger.Referent));
        if (read is null || session.Targets.Count != 0) return null;
        var frame = new TriggeredAbilityDef(trigger, read) { Word = word, Optional = optional };
        return Matches(frame) ? (frame, []) : null;
    }
}
