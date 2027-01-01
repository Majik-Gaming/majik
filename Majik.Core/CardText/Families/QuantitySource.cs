using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>A counted <see cref="Quantity"/> as the C# of a generated definition (#6076).</summary>
internal static class QuantitySource
{
    public static string? Write(Quantity quantity, DefinitionSourceWriter writer) => quantity switch
    {
        _ when quantity == Quantity.YourLife => "Quantity.YourLife",
        _ when quantity == Quantity.YourParty => "Quantity.YourParty",
        Quantity.CountOf { Selector: ZoneSelector zone } count =>
            Of(count.EachGraveyard ? "CountInEachGraveyard" : "Count", zone, writer),
        Quantity.CardTypesOf { Selector: ZoneSelector zone } => Of("CardTypesAmong", zone, writer),
        Quantity.ManaValuesOf { Selector: ZoneSelector zone } => Of("ManaValuesAmong", zone, writer),
        Quantity.DistinctOf { Selector: ZoneSelector zone, Measure: Quantity.DistinctMeasure.Name } => Of("DistinctNamesAmong", zone, writer),
        Quantity.DistinctOf { Selector: ZoneSelector zone, Measure: Quantity.DistinctMeasure.Color } => Of("ColorsAmong", zone, writer),
        Quantity.GreatestManaValueOf { Selector: ZoneSelector zone } => Of("GreatestManaValue", zone, writer),
        Quantity.TotalManaValueOf { Selector: ZoneSelector zone } => Of("TotalManaValue", zone, writer),
        Quantity.AtLeastZero(var inner) when Write(inner, writer) is { } source => $"Quantity.Nonnegative({source})",
        Quantity.BasicLandTypesOf { Selector: ZoneSelector zone } => Of("BasicLandTypesAmong", zone, writer),
        Quantity.Constant number => $"Quantity.Of({DefinitionLiterals.Number(number.Value)})",
        // Added from the left: a sum on the right would be read back as another tree.
        Quantity.Sum(var a, var b) when b is not Quantity.Sum && Write(a, writer) is { } first && Write(b, writer) is { } second => $"{first} + {second}",
        Quantity.Product(var a, var times) when Write(a, writer) is { } factor && a is not Quantity.Sum =>
            $"{factor} * {DefinitionLiterals.Number(times)}",
        _ => null,
    };

    private static string? Of(string method, ZoneSelector zone, DefinitionSourceWriter writer)
    {
        writer.Namespaces.Add("Majik.Core.Targeting");
        var filter = zone.Filter == ObjectFilter.Any ? "" : writer.Filter(zone.Filter);
        if (filter is null) return null;
        if (zone.Zone == ZoneType.Battlefield) return $"Quantity.{method}(Selector.Permanents({filter}))";
        writer.Namespaces.Add("Majik.Core.Zones");
        return $"Quantity.{method}(Selector.CardsIn(ZoneType.{zone.Zone}{(filter.Length == 0 ? "" : ", " + filter)}))";
    }
}
