namespace Majik.Core.Tests.Definitions.Cases;

// A bare "dies" watcher fires on a graveyard departure, including sacrifice, and never on exile (CR 603.6c, 700.4).
internal sealed class DeathGainControlDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string end = " dies, gain control of target creature.";
        if (line.Length <= start.Length + end.Length || !line.StartsWith(start, StringComparison.Ordinal)
            || !line.EndsWith(end, StringComparison.Ordinal)) return null;

        return DepartureText.NamesSelf(face, line[start.Length..^end.Length]) ? DepartureFirings.Dies : null;
    }
}
