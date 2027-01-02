namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 603.10a: the source's departure fires even if the source is itself a token.
internal sealed class CountedCreatureTokenDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string effect = " leaves the battlefield, create a number of ";
        var at = line.IndexOf(effect, StringComparison.Ordinal);
        return at > start.Length && line.StartsWith(start, StringComparison.Ordinal)
            && line.EndsWith(" creature tokens equal to its power.", StringComparison.Ordinal)
            && DepartureText.NamesSelf(face, line[start.Length..at]) ? new(1, 1, 1) : null;
    }
}
