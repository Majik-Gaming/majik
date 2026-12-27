using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefRepeatThisTurnCase : RecordCase<EffectDef.RepeatThisTurn>
{
    protected override EffectDef.RepeatThisTurn Make() => new(new TriggeredAbilityDef(
        new TriggerDef.SpellCast(TriggerPlayer.You, new CostSpellFilter.Type(CardType.Creature)),
        new EffectDef.Draw(QuantityDef.Of(1))));
}
