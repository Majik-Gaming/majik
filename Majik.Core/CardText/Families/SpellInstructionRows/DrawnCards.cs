using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>How many cards a player draws: a printed number (<see cref="CardCount"/>) or the announced "X cards".</summary>
internal static class DrawnCards
{
    private const string Announced = "X cards";

    internal static QuantityDef? Read(ReadOnlySpan<char> words) =>
        words is Announced ? QuantityDef.AnnouncedX
        : CardCount.Read(words) is { } printed ? new QuantityDef.Fixed(printed) : null;

    internal static string? Words(QuantityDef count) =>
        count == QuantityDef.AnnouncedX ? Announced : count is QuantityDef.Fixed number ? CardCount.Words(number.Value) : null;
}
