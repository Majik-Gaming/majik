using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A printed number ("+3", "-1", "0").</summary>
    [Metadata.DefinitionScalar]
    public sealed record Fixed(int Value) : QuantityDef
    {
        internal override bool CanReadForPlayer => true;
        internal override int For(Players.Player you) => Value;
        internal override Game.DamageDivisionSpec DivideAtAnnouncement(int targetSlot) => new(Value, targetSlot);

        internal override int Evaluate(EffectContext context) => Value;

        internal override int? Printed => Value;

        internal override string? SacrificeCountWords => Value > 1 && CardCount.Words(Value, extended: true) is { } cards
            ? cards[..^" cards".Length] : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.Fixed({DefinitionLiterals.Number(Value)})";
    }
}
