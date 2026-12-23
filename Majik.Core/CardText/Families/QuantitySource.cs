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
        Quantity.CountOf { Selector: ZoneSelector zone } => Of("Count", zone, writer),
        Quantity.CardTypesOf { Selector: ZoneSelector zone } => Of("CardTypesAmong", zone, writer),
        Quantity.BasicLandTypesOf { Selector: ZoneSelector zone } => Of("BasicLandTypesAmong", zone, writer),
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
