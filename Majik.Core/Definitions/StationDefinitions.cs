using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

/// <summary>The builder call of a Station line.</summary>
public static class StationDefinitions
{
    /// <summary>"Station" (CR 702.184a): the next ability in printed order.</summary>
    public static CardDefinitionBuilder WithStation(this CardDefinitionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithAbility(Station.Frame());
    }
}
