using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// Both keywords fire for the permanent's own death, including sacrifice (CR 702.79a, 702.93a).
internal sealed class ReturnOnDeathDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line) =>
        LineText.Bare(line) is "Persist" or "Undying" ? DepartureFirings.Dies : null;
}
