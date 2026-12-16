namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ZeroFiringDepartureCases : DepartureCase.Named
{
    internal override IEnumerable<NamedDeparture> Faces() =>
    [
        new("Vaultborn Tyrant", default), // A token does not satisfy the intervening condition (CR 603.4).
        NamedDeparture.NotBuilt("Emrakul, the Aeons Torn", "The graveyard shuffle line is unproved in the card record."),
        NamedDeparture.NotBuilt("Murderous Rider", "The dies line is unproved in the card record."),
    ];
}
