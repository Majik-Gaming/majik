namespace Majik.Core.Definitions;

public static class MaxSpeedDefinitions
{
    /// <summary>CR 702.178. Add the abilities of a max speed line using their regular builder calls.</summary>
    public static CardDefinitionBuilder WithMaxSpeed(this CardDefinitionBuilder builder,
        Func<CardDefinitionBuilder, CardDefinitionBuilder> ability)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(ability);
        var children = ability(CardDefinition.Artifact("max speed", "")).Build().Faces[0].Abilities;
        return builder.WithAbility(new MaxSpeedDef(children));
    }
}
