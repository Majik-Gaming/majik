namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SuspectOnDeathDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string tail = " dies, you gain 3 life and suspect up to one target creature an opponent controls.";
        var split = line.IndexOf(tail, StringComparison.Ordinal);
        return split > start.Length && line.StartsWith(start, StringComparison.Ordinal)
            && DepartureText.NamesSelf(face, line[start.Length..split]) ? DepartureFirings.Dies : null;
    }
}
