namespace Majik.Core.Tests.Definitions.Cases;

// A look triggered by dying requires a move to the graveyard (CR 700.4, 603.6c).
internal sealed class DiesLookAtLibraryDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string middle = " dies, look at the top ";
        var at = line.IndexOf(middle, StringComparison.Ordinal);
        return at > start.Length && line.StartsWith(start, StringComparison.Ordinal)
            && DepartureText.NamesSelf(face, line[start.Length..at])
            && line.Contains(" cards of your library. You may reveal a creature card with power ", StringComparison.Ordinal)
            ? DepartureFirings.Dies : null;
    }
}
