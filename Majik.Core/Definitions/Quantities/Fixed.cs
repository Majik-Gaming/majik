using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A printed number ("+3", "-1", "0").</summary>
    [Metadata.DefinitionScalar]
    public sealed record Fixed(int Value) : QuantityDef
    {
        internal override Game.DamageDivisionSpec DivideAtAnnouncement(int targetSlot) => new(Value, targetSlot);

        internal override int Evaluate(EffectContext context) => Value;

        internal override int? Printed => Value;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.Fixed({DefinitionLiterals.Number(Value)})";
    }
}
