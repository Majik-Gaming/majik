using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

/// <summary>The builder call of a crew line.</summary>
public static class CrewDefinitions
{
    /// <summary>"Crew <paramref name="power"/>" (CR 702.122a): the next ability in printed order.</summary>
    public static CardDefinitionBuilder WithCrew(this CardDefinitionBuilder builder, int power)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithAbility(CrewAndSaddle.Frame(power));
    }
}
