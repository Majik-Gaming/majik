using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LibraryPlaceCase : RecordCase<LibraryPlace>
{
    protected override LibraryPlace Make() => new(LibraryPosition.Ordinal, new QuantityDef.Fixed(3));

    internal override IEnumerable<object> Different() =>
        [LibraryPlace.Top, LibraryPlace.Bottom, new LibraryPlace(LibraryPosition.Ordinal, new QuantityDef.Fixed(2))];
}
