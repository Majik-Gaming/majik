using Majik.Core.CardText;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>Measures of the source spell's payment (CR 106.1, 601.2h). A stack copy has its own empty receipt
    /// (CR 707.10), even though its resolution may still name the original card.</summary>
    internal abstract record CastManaSpent : QuantityDef
    {
        internal sealed override int Evaluate(EffectContext context) => Measure(
            context.Resolution.ResolvingSpellCopy?.ManaSpent
            ?? (context.SourceCard is null ? ManaSpent.None : context.SourceView.Cast.ManaSpent));

        /// <summary>CR 400.7d, 614.12. A permanent spell's payment as it enters; 0 for every other way in.</summary>
        internal sealed override int OnEntry(Effects.ZoneMoveIntent entry, Cards.Permanent source, Players.Player you) =>
            entry.FromZone == Zones.ZoneType.Stack ? OnSource(source, you) : 0;

        internal sealed override int OnSource(Cards.Permanent source, Players.Player you) => Measure(source.CastOfThisObject.ManaSpent);

        internal sealed override bool NeedsCastValues => true;

        internal abstract int Measure(ManaSpent spent);

        internal abstract override Payments.PaymentPreference? PaymentWish { get; }

        internal sealed record Colors : CastManaSpent
        {
            internal override Payments.PaymentPreference? PaymentWish => new(Payments.PaymentMeasure.Colors);

            internal override int Measure(ManaSpent spent) => spent.IsEmpty ? 0 : spent.DistinctColors.Count;
            internal override string CountedNoun(bool plural) =>
                plural ? "colors of mana spent to cast this spell" : "color of mana spent to cast this spell";
            internal override string CountValueWords => CardText.Families.SharedQuantityWords.ColorsSpent;
            internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CastManaSpent.Colors()";
        }

        internal sealed record Total : CastManaSpent
        {
            internal override Payments.PaymentPreference? PaymentWish => null;

            internal override int Measure(ManaSpent spent) => spent.Total;
            internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CastManaSpent.Total()";
        }

        internal sealed record OfColor(ManaColor Color) : CastManaSpent
        {
            internal override Payments.PaymentPreference? PaymentWish => new(Payments.PaymentMeasure.OfColor, Color);

            internal override int Measure(ManaSpent spent) => spent.OfColor(Color);
            internal override string SourceIn(DefinitionSourceWriter writer) =>
                writer.Using("Majik.Core.ValueObjects", $"new QuantityDef.CastManaSpent.OfColor(ManaColor.{Color})");
        }

        /// <summary>"At least three mana of the same color was spent" asks the most of any one color.</summary>
        internal sealed record MostOfAColor : CastManaSpent
        {
            internal override Payments.PaymentPreference? PaymentWish => new(Payments.PaymentMeasure.MostOfAColor);

            internal override int Measure(ManaSpent spent) => spent.MostOfAColor;
            internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CastManaSpent.MostOfAColor()";
        }
    }
}
