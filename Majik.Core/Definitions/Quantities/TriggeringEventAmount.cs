using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The actual number captured for this firing (CR 119.9, 603.2c, 608.2h, 614.6, 701.9a).
    /// Each instruction binds to the kind of event that supplied its number.</summary>
    internal sealed record TriggeringEventAmount(TriggerAmountKind Kind) : QuantityDef
    {
        public TriggerAmountKind Kind { get; } = Kind == TriggerAmountKind.Attackers || CanRead(Kind) ? Kind
            : throw new ArgumentOutOfRangeException(nameof(Kind));

        internal static bool CanRead(TriggerAmountKind kind) => kind is TriggerAmountKind.Discard or TriggerAmountKind.LifeGain
            || IsDamage(kind);

        internal static QuantityDef? DamageOf(TriggerAmountKind kind) =>
            kind == TriggerAmountKind.CombatDamage ? new TriggeringCombatDamage()
            : IsDamage(kind) ? new TriggeringEventAmount(kind) : null;

        internal static bool IsCombatDamage(QuantityDef? value) => value is TriggeringCombatDamage
            or TriggeringEventAmount { Kind: TriggerAmountKind.CombatDamageReceived or TriggerAmountKind.CombatDamageDealt };

        internal static bool IsDamage(QuantityDef value) =>
            value is TriggeringCombatDamage || value is TriggeringEventAmount { Kind: var kind } && IsDamage(kind);

        internal static bool IsDamage(TriggerAmountKind kind) => kind is TriggerAmountKind.DamageReceived
            or TriggerAmountKind.CombatDamageReceived or TriggerAmountKind.DamageDealt or TriggerAmountKind.CombatDamageDealt;

        internal override string? SacrificeCountWords => IsDamage(Kind) ? "that many" : null;

        internal override TriggerOffer EventAmountOffer => Kind switch
        {
            TriggerAmountKind.Discard => TriggerOffer.DiscardAmount,
            TriggerAmountKind.Attackers => TriggerOffer.AttackersAmount,
            TriggerAmountKind.LifeGain => TriggerOffer.LifeGainAmount,
            TriggerAmountKind.DamageReceived => TriggerOffer.DamageReceivedAmount,
            TriggerAmountKind.CombatDamageReceived => TriggerOffer.CombatDamageReceivedAmount,
            TriggerAmountKind.DamageDealt => TriggerOffer.DamageDealtAmount,
            TriggerAmountKind.CombatDamageDealt => TriggerOffer.CombatDamageDealtAmount,
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };

        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringAmount;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.CardText.Families", $"new QuantityDef.TriggeringEventAmount(TriggerAmountKind.{Kind})");
    }
}
