using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A resolution-time amount multiplied by a fixed number (CR 608.2h).</summary>
    public sealed record Scaled(QuantityDef Inner, int Multiplier) : QuantityDef
    {
        internal override bool ReadsTargetSlot => Inner.ReadsTargetSlot;

        internal override TriggerOffer EventAmountOffer => Inner.EventAmountOffer;
        internal override bool ReadsFiringAmount => Inner.ReadsFiringAmount;

        internal override int Evaluate(EffectContext context) => Inner.Evaluate(context) * Multiplier;

        internal override int OnEntry(Effects.ZoneMoveIntent entry, Cards.Permanent source, Players.Player you) =>
            Inner.OnEntry(entry, source, you) * Multiplier;
        internal override int OnSource(Cards.Permanent source, Players.Player you) => Inner.OnSource(source, you) * Multiplier;
        internal override bool NeedsCastValues => Inner.NeedsCastValues;
        internal override Payments.PaymentPreference? PaymentWish => Multiplier > 0 ? Inner.PaymentWish : null;

        internal override bool CanReadForPlayer => Inner.CanReadForPlayer;
        internal override int For(Players.Player you) => Inner.For(you) * Multiplier;
        internal override int ForCast(Players.Player you, Cards.Card spell) => Inner.ForCast(you, spell) * Multiplier;

        internal override string? ResolutionManaWords(int basis, int targetSlot) =>
            basis is >= 0 and <= CountQuantityFamily.Largest && CountQuantityFamily.CountedWords(this) is { } words
                ? CounterManaWords.PrintPerObject(basis, words) : null;

        internal override int? Printed => Inner.Printed * Multiplier;
        internal override int? XMultiplier => Inner is X ? Multiplier : base.XMultiplier;

        internal override int? OpponentMultiplier => Inner is Opponents ? Multiplier : null;

        internal override (Layers.Quantity Expression, int? Each)? AsCounted =>
            Inner is InView view ? (view.Expression, Multiplier) : null;

        internal override bool AboveZero(SpellEmptinessProbe probe) => Multiplier switch
        {
            > 0 => Inner.AboveZero(probe),
            0 => false,
            _ => base.AboveZero(probe),
        };

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Inner.SourceIn(writer) is { } inner ? $"new QuantityDef.Scaled({inner}, {DefinitionLiterals.Number(Multiplier)})" : null;
    }
}
