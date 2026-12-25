namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LibraryLookDepartureCases : DepartureCase.Named
{
    // CR 603.10a — it watches permanents leaving, itself among them, whatever zone they go to.
    internal override IEnumerable<NamedDeparture> Faces() => [new("Nefarious Imp", new(1, 1, 1))];
}
