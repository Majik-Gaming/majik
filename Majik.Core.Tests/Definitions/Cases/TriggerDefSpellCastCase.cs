using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSpellCastCase : RecordCase<TriggerDef.SpellCast>
{
    protected override TriggerDef.SpellCast Make() => new(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature));

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Artifact)),
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Enchantment)),
        new TriggerDef.SpellCast(TriggerPlayer.You, null),
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Instant)),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherInstantOrSorcery(usesAnd: false)),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherCreatureOrDragon(usesAnd: true)),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, null),
        new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, EitherInstantOrSorcery(usesAnd: false)),
        new TriggerDef.SpellCast(TriggerPlayer.APlayer, null),
        new TriggerDef.SpellCast(TriggerPlayer.You, EitherCreatureOrDragon(usesAnd: false)),
    ];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, new CostSpellFilter.Type(CardType.Creature)),
        // CR 601.2i: your own cast takes any filter the spell alone answers; these two read its caster or the source.
        () => _ = new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.ChosenType()),
        () => _ = new TriggerDef.SpellCast(TriggerPlayer.APlayer, new CostSpellFilter.Type(CardType.Creature)),
        () => _ = new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, EitherInstantOrSorcery(usesAnd: true)),
        () => _ = new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, EitherCreatureOrDragon(usesAnd: false)),
    ];

    private static CostSpellFilter EitherInstantOrSorcery(bool usesAnd) =>
        new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant),
            new CostSpellFilter.Type(CardType.Sorcery), usesAnd);

    private static CostSpellFilter EitherCreatureOrDragon(bool usesAnd) =>
        new CostSpellFilter.Either(new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature)),
            new CostSpellFilter.Subtype(CardSubtype.Dragon), usesAnd);
}
