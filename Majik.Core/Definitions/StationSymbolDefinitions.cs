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

    /// <summary>The same symbol with its abilities written as the builder calls of a generated file.</summary>
    public static CardDefinitionBuilder WithStationSymbol(this CardDefinitionBuilder builder, int counters,
        StationCreature? creature, Func<CardDefinitionBuilder, CardDefinitionBuilder> abilities)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(abilities);
        var under = abilities(CardDefinition.Artifact("station symbol", "")).Build().Faces[0].Abilities;
        return builder.WithStationSymbol(counters, creature, [.. under]);
    }
}
