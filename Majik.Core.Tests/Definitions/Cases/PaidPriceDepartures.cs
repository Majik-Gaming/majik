namespace Majik.Core.Tests.Definitions.Cases;

// Cards cast for an evoke or warp price. "Leaves the battlefield" fires on every departure (CR 603.6c); "this creature
// or another ... dies" fires when the source dies (CR 700.4), not when it is exiled.
internal sealed class PaidPriceDepartures : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Nevermaker", new(1, 1, 1)),
        new("Offalsnout", new(1, 1, 1)),
        new("Spitebellows", new(1, 1, 1)),
        new("Susurian Voidborn", DepartureFirings.Dies),
    ];
}
