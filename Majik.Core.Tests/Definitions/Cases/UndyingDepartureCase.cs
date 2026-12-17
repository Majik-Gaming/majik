using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// Undying is an intrinsic dies trigger, including when the permanent is sacrificed (CR 702.93a).
internal sealed class UndyingDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line) =>
        (line == "Undying" || (line.StartsWith("Undying (", StringComparison.Ordinal) && LineText.Bare(line) == "Undying"))
            ? DepartureFirings.Dies : null;
}
