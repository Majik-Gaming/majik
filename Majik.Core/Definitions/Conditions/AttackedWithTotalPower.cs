using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"If you attacked with creatures with total power N or greater this combat" (pack tactics): a fact of the
    /// declaration that made this firing, not of the creatures attacking now (CR 508.3a, 603.4, 113.7a). Only an attack
    /// trigger carries it.</summary>
    public sealed record AttackedWithTotalPower(int Minimum) : ConditionDef
    {
        internal override bool AsksTheAttack => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The declared attacking power is read from the firing's attack.");

        internal override bool Holds(EffectContext context) => Met(context.Resolution.TriggeringAttack);

        internal override bool Holds(Permanent source, Player you) =>
            throw new NotSupportedException("The declared attacking power is read from the firing's attack.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing => Met(firing.TriggeringAttack);

        private bool Met(TriggeringAttack? attack) => attack?.DeclaredPowerTotal >= Minimum;
    }
}
