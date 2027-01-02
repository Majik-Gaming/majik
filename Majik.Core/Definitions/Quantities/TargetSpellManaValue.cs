using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Rules;
using Majik.Core.Spells;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The targeted spell's mana value, including any X it announced (CR 202.3e, 608.2b).</summary>
    public sealed record TargetSpellManaValue(int Slot) : QuantityDef
    {
        internal override bool ReadsTargetSlot => true;

        internal override string PrintedObjectAmount => ObjectAmountWords.SpellManaValue;

        internal override string TokenBatchObjectWords => PrintedObjectAmount;

        internal override string? ResolutionManaWords(int basis, int targetSlot) =>
            basis == 0 && Slot == targetSlot ? CounterManaWords.Where + CounterManaWords.ManaValue : null;

        internal override int? ForecastResolutionAmount(Players.Player caster, Cards.ICard casting, ISpell target, int? announcedX) =>
            SpellManaValue.Of(target);

        internal override int Evaluate(EffectContext context) =>
            context.Target(Slot) is ISpell spell ? SpellManaValue.Of(spell) : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.TargetSpellManaValue({DefinitionLiterals.Number(Slot)})";
    }
}
