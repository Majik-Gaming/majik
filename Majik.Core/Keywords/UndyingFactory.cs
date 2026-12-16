using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Keywords;

/// <summary>CR 702.93, 702.93a — undying returns the object with a +1/+1 counter.</summary>
public static class UndyingFactory
{
    internal const string Keyword = "Undying";

    public static TriggeredAbility Build(Creature source) => Build(source, replacements: null);

    /// <summary>Build undying for the caller to attach to its bearer.</summary>
    public static TriggeredAbility Build(Permanent source, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(source);
        var controller = source.Controller ?? source.Owner
            ?? throw new InvalidOperationException("Undying source must have a controller or owner");
        return ReturnOnDeath.Build(source, controller, Keyword, CounterType.PlusOnePlusOne, replacements);
    }
}
