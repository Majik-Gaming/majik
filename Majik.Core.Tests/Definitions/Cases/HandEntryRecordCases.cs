using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefYourCreatureSubtypeGroupHitsAPlayerCase : RecordCase<TriggerDef.YourCreatureSubtypeGroupHitsAPlayer>
{
    protected override TriggerDef.YourCreatureSubtypeGroupHitsAPlayer Make() => new(CardSubtype.Dragon);
}

internal sealed class EffectDefMayPutFromHandCase : RecordCase<EffectDef.MayPutFromHand>
{
    protected override EffectDef.MayPutFromHand Make() =>
        new(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage());

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.MayPutFromHand(new CostSpellFilter.Type(CardType.Creature), new QuantityDef.TriggeringCombatDamage()),
        new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard()),
        new EffectDef.MayPutFromHand(new CostSpellFilter.Type(CardType.Creature)) { HasteDuration = DurationDef.Indefinite },
        new EffectDef.MayPutFromHand(new CostSpellFilter.Type(CardType.Creature)) { HasteDuration = DurationDef.UntilEndOfTurn },
        new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), QuantityDef.Of(0)),
        new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage())
            { StampsEntry = true },
        new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage())
            { MaximumCount = QuantityDef.Of(2) },
        new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringCombatDamage())
            { AdditionalCounters = Seq.Of(new EntryCounterDef(CounterType.PlusOnePlusOne, QuantityDef.Of(1), Type: CardType.Creature)) },
    ];
}

internal sealed class EffectDefRevealCreaturesToBattlefieldThenShuffleCase
    : RecordCase<EffectDef.RevealCreaturesToBattlefieldThenShuffle>
{
    protected override EffectDef.RevealCreaturesToBattlefieldThenShuffle Make() => new(new QuantityDef.VotesFor("wild"));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.RevealCreaturesToBattlefieldThenShuffle(QuantityDef.Of(1))];
}
