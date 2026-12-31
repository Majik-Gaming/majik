namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c and 701.54d. A copied creature's death triggers its temptation.
internal sealed class DiesTemptDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line) =>
        line == "When this creature dies, the Ring tempts you." ? DepartureFirings.Dies : null;
}
