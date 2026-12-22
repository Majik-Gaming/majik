namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>CR 603.10a: "a creature dies" includes the watcher's own death, when the watcher is a creature the words
/// name.</summary>
internal sealed class WatchedDeathDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Gristle Grinner", DepartureFirings.Dies),
        new("Lumberknot", DepartureFirings.Dies),
        new("Sultai Flayer", DepartureFirings.Dies),
        new("Ulvenwald Observer", DepartureFirings.Dies),
    ];
}
