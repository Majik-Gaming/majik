using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

/// <summary>CR 122.6, 614.1c, 614.12. A permanent's own replacement puts counters on the incoming object in one
/// placement. The amount and condition see the battlefield and zones before the move, with its new controller as "you".</summary>
internal sealed record OwnEntryCountersDef(CounterType Kind, QuantityDef Amount, ConditionDef? Condition = null,
    bool Unless = false, string? GrantedKeyword = null) : FrameDef
{
    internal Payments.PaymentPreference? PaymentWish =>
        (Condition as ConditionDef.CountAtLeast)?.PaymentWish(Unless) ?? Amount.PaymentWish;

    internal override void Materialize(FrameBuildContext context) => context.Replace(ReplacementFor(context.Card));

    internal EntersWithCountersReplacement ReplacementFor(ICard card) =>
        new(card, _ => Kind, entry => entry.Card is Permanent source
            && EntryCounters.EnteringController(entry, source) is { } you ? Counters(entry, source, you) : 0)
        { AndKeyword = GrantedKeyword };

    internal int Counters(ZoneMoveIntent entry, Permanent source, Player you) =>
        Condition is { } condition && condition.HoldsOnEntry(entry, source, you) == Unless
            ? 0 : Amount.OnEntry(entry, source, you);
}
