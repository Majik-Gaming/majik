using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Mana;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The mana actually spent on the cast that fired the ability (CR 106.1, 601.2h–i, 603.2).
    /// The firing keeps the total even after the spell leaves the stack (CR 608.2h).</summary>
    internal sealed record TriggeringCastManaSpent : QuantityDef
    {
        private static readonly CastManaSpent.Total Total = new();

        internal static int Measure(ManaSpent receipt) => Total.Measure(receipt);

        public bool SaysCastIt { get; init; }

        internal override TriggerOffer EventAmountOffer => TriggerOffer.CastManaSpent;

        internal override string? PrintedObjectAmount => SaysCastIt ? ObjectAmountWords.OwnCastManaSpentWords : null;

        internal override string TokenBatchObjectWords =>
            PrintedObjectAmount ?? ObjectAmountWords.CastManaSpentWords;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringCastManaSpent;

        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringCastManaSpent ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.TriggeringCastManaSpent()" + (SaysCastIt ? " { SaysCastIt = true }" : "");
    }
}
