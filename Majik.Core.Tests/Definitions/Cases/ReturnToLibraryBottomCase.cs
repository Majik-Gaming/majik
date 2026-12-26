using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ReturnToLibraryBottomCase : RecordCase<ReturnTo.LibraryBottom>
{
    protected override ReturnTo.LibraryBottom Make() => new();
}
