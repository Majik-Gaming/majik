using Majik.Core.CardText.Families;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 601.2d: a total the caster or activating player divides among one slot's targets, as damage or as shields.
    /// The cast and the activation ask for the division; each target keeps its share at resolution.</summary>
    internal abstract record DividedAmongTargets : EffectDef
    {
        private protected DividedAmongTargets(int targetSlot, QuantityDef amount, bool prevents)
        {
            ArgumentNullException.ThrowIfNull(amount);
            TargetSlot = targetSlot;
            Amount = amount;
            var division = amount.DivideAtAnnouncement(targetSlot)
                ?? throw new ArgumentException("A division needs a fixed amount or a quantity read from the view.", nameof(amount));
            Division = division with { Prevents = prevents };
        }

        internal int TargetSlot { get; }
        internal QuantityDef Amount { get; }
        [DefinitionDerived("The constructor builds the announcement from Amount and TargetSlot.")]
        internal DamageDivisionSpec Division { get; }

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => probe => Division.TotalFor(probe.Caster) > 0;

        // The cast holds one announcement. An independent instruction can have other target slots (CR 601.2c–d).
        internal static DividedAmongTargets? In(EffectDef? effect)
        {
            if (effect is not Sequence sequence) return effect as DividedAmongTargets;
            DividedAmongTargets? division = null;
            for (var i = 0; i < sequence.Steps.Count; i++)
            {
                if (In(sequence.Steps[i]) is not { } found) continue;
                if (division is not null) throw new ArgumentException("A spell can record one division.", nameof(effect));
                division = found;
            }
            return division;
        }
    }
}
