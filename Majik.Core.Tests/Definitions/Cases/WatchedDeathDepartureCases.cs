namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>CR 603.10a: "a creature dies" includes the watcher's own death, when the watcher is a creature the words
/// name.</summary>
internal sealed class WatchedDeathDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        // Their own shadow or flying qualifies when the printed source and its copy die.
        new("Dauthi Ghoul", DepartureFirings.Dies),
        new("Archghoul of Thraben", DepartureFirings.Dies),
        new("Butcher of Malakir", DepartureFirings.Dies),
        new("Headless Rider", DepartureFirings.Dies),
        new("Nick Valentine, Private Eye", DepartureFirings.Dies),
        new("Pawn of Ulamog", DepartureFirings.Dies),
        // "Rat King or another nontoken creature you control leaves the battlefield": exile too.
        new("Rat King, Pale Piper", new DepartureFirings(1, 1, 1)),
        new("Rotlung Reanimator", DepartureFirings.Dies),
        new("Scrapheap", DepartureFirings.Dies),
        new("Soulcatcher", DepartureFirings.Dies),
        new("Sultai Flayer", DepartureFirings.Dies),
        // The source leaving without dying is the exile scenario only.
        new("Three Tree Scribe", new DepartureFirings(0, 0, 1)),
        new("Totentanz, Swarm Piper", DepartureFirings.Dies),
        new("Ulvenwald Observer", DepartureFirings.Dies),
        // "Vela or another creature you control leaves the battlefield": exile is a leaving too.
        new("Vela the Night-Clad", new DepartureFirings(1, 1, 1)),
        new("Vengeful Dead", DepartureFirings.Dies),
    ];
}
