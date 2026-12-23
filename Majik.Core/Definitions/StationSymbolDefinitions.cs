using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>The builder call of a station symbol.</summary>
public static class StationSymbolDefinitions
{
    /// <summary>"<paramref name="counters"/>+ | …" (CR 721.2): the abilities printed under the symbol, and with a
    /// power and toughness box (<paramref name="creature"/>) the creature it makes the permanent.</summary>
    public static CardDefinitionBuilder WithStationSymbol(
        this CardDefinitionBuilder builder, int counters, StationCreature? creature, params AbilityDef[] abilities)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(abilities);
        return builder.WithAbility(new StationSymbolDef(counters, Seq.Of<AbilityDef>(abilities), creature));
    }
}
