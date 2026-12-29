using Majik.Core.Abilities;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal enum Departure
{
    Graveyard,
    Sacrificed,
    Exile,
}

internal readonly record struct DepartureFirings(int Graveyard, int Sacrificed, int Exile)
{
    internal static DepartureFirings Dies => new(1, 1, 0);

    internal int For(Departure departure) => departure switch
    {
        Departure.Graveyard => Graveyard,
        Departure.Sacrificed => Sacrificed,
        Departure.Exile => Exile,
        _ => throw new ArgumentOutOfRangeException(nameof(departure)),
    };

    public static DepartureFirings operator +(DepartureFirings left, DepartureFirings right) =>
        new(left.Graveyard + right.Graveyard, left.Sacrificed + right.Sacrificed, left.Exile + right.Exile);
}

// A named entry covers the whole face. A line rule contributes once per printed line it matches.
internal abstract class DepartureCase
{
    internal abstract class Named : DepartureCase
    {
        internal abstract IEnumerable<NamedDeparture> Faces();
    }

    internal abstract class LineRule : DepartureCase
    {
        internal abstract DepartureFirings? Match(string face, string line);
    }
}

internal readonly record struct NamedDeparture(
    string Face, DepartureFirings Firings, ZoneTriggerTiming? GraveyardTiming = null, string? Unproved = null,
    string? GraveyardCard = null)
{
    internal static NamedDeparture NotBuilt(string face, string reason) => new(face, default, Unproved: reason);
}

internal readonly record struct DepartureExpectation(
    DepartureFirings Firings, string? Declaration = null, ZoneTriggerTiming? GraveyardTiming = null, string? Unproved = null,
    string? GraveyardCard = null)
{
    internal ZoneType FunctionalZone(ZoneTriggerTiming timing) =>
        GraveyardTiming == timing ? ZoneType.Graveyard : ZoneType.Battlefield;

    internal string? FiringProblem(string face, Departure departure, int printed, int copied)
    {
        var expected = Firings.For(departure);
        return printed == expected && copied == expected ? null
            : $"{face} / {departure}: expected {expected}, printed fired {printed}, copy fired {copied} ({Declaration ?? "no departure case"})";
    }

    internal string? WatcherProblem(string face, Departure departure, bool hasWatcher) =>
        Unproved is not null && hasWatcher
            ? $"{face} / {departure}: {Declaration} marks a departure trigger NotBuilt ({Unproved}); replace it with the built expectation"
            : null;
}
