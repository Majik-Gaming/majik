using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

// A bare "dies" watcher fires on a graveyard departure, including sacrifice, and never on exile (CR 603.6c, 700.4).
internal sealed class DeathGainControlDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string start = "When ";
        const string middle = " dies, ";
        if (!line.StartsWith(start, StringComparison.Ordinal)) return null;
        line = LineSplitter.WithoutReminderText(line);
        var endOfSubject = line.IndexOf(middle, StringComparison.Ordinal);
        if (endOfSubject <= start.Length || line[(endOfSubject + middle.Length)..] is not
            ("gain control of target creature." or "you gain control of all enchantments.")) return null;

        return DepartureText.NamesSelf(face, line[start.Length..endOfSubject]) ? DepartureFirings.Dies : null;
    }
}
