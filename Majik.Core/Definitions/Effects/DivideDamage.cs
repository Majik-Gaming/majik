using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Definitions.Storage;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 601.2d and 608.2b — divide damage when casting a spell or activating an ability.
    /// At resolution the recorded position keeps its assigned amount even when other targets are illegal.</summary>
    internal sealed record DivideDamage : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal DivideDamage(int targetSlot, QuantityDef.Fixed amount) : this(targetSlot, amount, new(amount.Value, targetSlot)) { }

        internal DivideDamage(int targetSlot, QuantityDef.InView amount)
            : this(targetSlot, amount, new(0, targetSlot) { AnnouncementAmount = amount.Expression }) { }

        private DivideDamage(int targetSlot, QuantityDef amount, DamageDivisionSpec division)
        {
            TargetSlot = targetSlot;
            Amount = amount;
            Division = division;
        }

        [DefinitionConstructor]
        private static DivideDamage FromDefinition(int targetSlot, QuantityDef amount) => amount switch
        {
            QuantityDef.Fixed fixedAmount => new(targetSlot, fixedAmount),
            QuantityDef.InView inView => new(targetSlot, inView),
            _ => throw new ArgumentException("A division needs a fixed amount or a quantity read from the view.", nameof(amount)),
        };

        internal int TargetSlot { get; }
        internal QuantityDef Amount { get; }
        [DefinitionDerived("The constructor builds the announcement from Amount and TargetSlot.")]
        internal DamageDivisionSpec Division { get; }

        // The cast holds one announcement. An independent instruction can have other target slots (CR 601.2c–d).
        internal static DivideDamage? In(EffectDef? effect)
        {
            if (effect is not Sequence sequence) return effect as DivideDamage;
            DivideDamage? division = null;
            for (var i = 0; i < sequence.Steps.Count; i++)
            {
                if (In(sequence.Steps[i]) is not { } found) continue;
                if (division is not null) throw new ArgumentException("A spell can record one division.", nameof(effect));
                division = found;
            }
            return division;
        }

        internal override BotIntent Intent => BotIntent.Burn;

        internal override Func<SpellEmptinessProbe, bool>? WouldChangeSpell => probe => Division.TotalFor(probe.Caster) > 0;

        public override bool TakesLife() => true;

        // CR 601.2d: how it is divided is not read, so a player it names is counted the whole.
        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            probe.Targeted.Contains(player) ? -LifeAmount(probe, Amount) : 0;

        internal override ValueTask Resolve(EffectContext context) =>
            Fx.DealAnnouncedDividedDamageAsync(context.Resolution, TargetSlot);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Amount.SourceIn(writer) is { } amount
            ? $"new EffectDef.DivideDamage({TargetSlot}, {amount})" : null;
    }
}
