namespace Majik.Core.Tests.Definitions.Cases;

// "Leaves the battlefield" fires on every departure, sacrifice and exile too (CR 603.6c).
internal sealed class LeavesDamageDrawDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string middle = " leaves the battlefield, each player draws cards equal to the amount of damage dealt to ";
        var at = line.IndexOf(middle, StringComparison.Ordinal);
        return at > start.Length && line.StartsWith(start, StringComparison.Ordinal)
            && DepartureText.NamesSelf(face, line[start.Length..at]) ? new(1, 1, 1) : null;
    }
}
