using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.79a, 702.93a — persist and undying differ in which counter they check and put on.</summary>
internal static class ReturnOnDeath
{
    internal const string PersistKeyword = "Persist";

    internal static TriggeredAbility Build(Permanent source, Player builtFor, string keyword, CounterType counter,
        ReplacementBus? replacements, TriggerIdentity? restored = null) =>
        new(restored, source, builtFor, ThisLeavesTheBattlefield.Dies,
            effects: [new Effect($"{keyword} — return to the battlefield with a counter",
                context => Return(context, source, counter, ResolvingGame.Replacements(context, replacements)))],
            activeZones: [ZoneType.Battlefield],
            // CR 603.4, 603.10a: the check reads what the permanent had before it died.
            interveningIfFor: firing => firing.SourceView(source).Status.Counters.Count(counter) == 0)
        {
            KeywordName = keyword,
            Program = TriggerProgram.OfKeyword(keyword),
        };

    private static ValueTask Return(ResolutionContext context, Permanent source, CounterType counter, ReplacementBus? replacements)
    {
        // CR 400.7: another incarnation of the same card in the graveyard is a different object.
        // CR 111.8: a token that has left the battlefield cannot return.
        if (source.IsToken || !context.SourceIsStillThatCard(source, ZoneType.Graveyard) || source.Owner is not { } owner)
            return ValueTask.CompletedTask;

        // CR 122.6, 614.1c: putting the counter on is part of entering, before the move is announced.
        var zones = ResolvingGame.Zones(context, built: null) ?? ZoneServiceRegistry.Get(owner)
            ?? Game.GameBuilder.ComposeServices(() => [owner], cards: null, replacementBus: replacements).Zones;
        return zones.MoveCardAsync(source, ZoneType.Graveyard, ZoneType.Battlefield, context, owner, entersWith: (counter, 1));
    }
}
