using Majik.Core.CardData;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.10a, 700.4. The departure guard makes both the original and its copy tokens.
// Each sees itself leave, including on exile. A creature also sees its own death.
internal sealed class WatchedDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        if (line.StartsWith("Whenever a token you control leaves the battlefield, ", StringComparison.Ordinal))
            return new DepartureFirings(1, 1, 1);
        if ((line.StartsWith("Whenever a creature dies, ", StringComparison.Ordinal)
                || line.StartsWith("Whenever a creature token dies, ", StringComparison.Ordinal))
            && EmbeddedCardRepository.Shared.GetByName(face)?.TypeLine.Split(' ').Contains("Creature") == true)
            return DepartureFirings.Dies;
        if ((line.StartsWith("Whenever an artifact you control is put into a graveyard from the battlefield, ", StringComparison.Ordinal)
                || line.StartsWith("Whenever an artifact is put into a graveyard from the battlefield, ", StringComparison.Ordinal))
            && EmbeddedCardRepository.Shared.GetByName(face)?.TypeLine.Split(' ').Contains("Artifact") == true)
            return DepartureFirings.Dies;
        return null;
    }
}
