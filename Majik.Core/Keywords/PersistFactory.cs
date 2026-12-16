using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Keywords;

/// <summary>CR 702.79, 702.79a — persist returns the object with a -1/-1 counter.</summary>
public static class PersistFactory
{
    internal const string Keyword = "Persist";

    public static TriggeredAbility Build(Creature source) => Build(source, replacements: null);

    /// <summary>Attach the marker and the persist ability to its bearer.</summary>
    public static TriggeredAbility Build(Permanent source, ReplacementBus? replacements)
    {
        ArgumentNullException.ThrowIfNull(source);
        var owner = source.Owner ?? throw new InvalidOperationException("Persist source must have an owner.");
        var controller = source.Controller ?? owner;
        source.AddAbility(new KeywordAbility(Keyword, source, controller));
        var trigger = ReturnOnDeath.Build(source, controller, Keyword, CounterType.MinusOneMinusOne, replacements);
        source.AddAbility(trigger);
        return trigger;
    }
}
