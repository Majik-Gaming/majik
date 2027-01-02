using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSpellCastCase : RecordCase<TriggerDef.SpellCast>
{
    protected override TriggerDef.SpellCast Make() => new(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Artifact)),
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Enchantment)),
        new TriggerDef.SpellCast(TriggerPlayer.You, null),
        new TriggerDef.SpellCast(TriggerPlayer.You, null) { KickedOnly = true },
        new TriggerDef.SpellCast(TriggerPlayer.You, null, null, new TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount()),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, null, null, new TriggerDef.SpellCast.AnnouncedTargetTest.Matching(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl, TriggerPlayer.You, TriggerDef.SpellCast.TargetCardinality.Any, null)),
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Instant)),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherInstantOrSorcery(usesAnd: false)),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherCreatureOrDragon(usesAnd: true)),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, null),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, EitherInstantOrSorcery(usesAnd: false)),
        new TriggerDef.SpellCast(TriggerPlayer.APlayer, new CostSpellFilter.Type(CardType.Creature)),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, new CostSpellFilter.Type(CardType.Creature)),
        new TriggerDef.SpellCast(TriggerPlayer.APlayer, null),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherCreatureOrDragon(usesAnd: false)),
        // CR 202.3: each mana value test, and the value or the counter in it.
        WithManaValue(new TriggerDef.SpellCast.ManaValueTest.AtLeast(3)),
        WithManaValue(new TriggerDef.SpellCast.ManaValueTest.AtMost(3)),
        WithManaValue(new TriggerDef.SpellCast.ManaValueTest.AtMost(4)),
        WithManaValue(new TriggerDef.SpellCast.ManaValueTest.EqualsCounters(CounterType.Charge, "this artifact")),
        WithManaValue(new TriggerDef.SpellCast.ManaValueTest.EqualsCounters(CounterType.Muster, "this artifact")),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        // CR 601.2i: all three casters take only filters the spell alone answers.
        Refuse(() => new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.ChosenType())),
        Refuse(() => new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, new CostSpellFilter.ChosenType())),
        Refuse(() => new TriggerDef.SpellCast(TriggerPlayer.APlayer, new CostSpellFilter.ChosenType())),
    ];

    private static TriggerDef.SpellCast WithManaValue(TriggerDef.SpellCast.ManaValueTest test) =>
        new(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)) { ManaValue = test };

    private static CostSpellFilter EitherInstantOrSorcery(bool usesAnd) =>
        new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant),
            new CostSpellFilter.Type(CardType.Sorcery), usesAnd);

    private static CostSpellFilter EitherCreatureOrDragon(bool usesAnd) =>
        new CostSpellFilter.Either(new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature)),
            new CostSpellFilter.Subtype(CardSubtype.Dragon), usesAnd);
}
