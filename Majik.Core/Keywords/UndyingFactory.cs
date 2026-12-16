using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Simulation;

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
        return BuildFor(source, controller, replacements);
    }

    internal static TriggeredAbility BuildFor(Permanent source, Player controller,
        ReplacementBus? replacements = null, TriggerIdentity? restored = null) =>
        ReturnOnDeath.Build(source, controller, Keyword, CounterType.PlusOnePlusOne, replacements, restored);
}
