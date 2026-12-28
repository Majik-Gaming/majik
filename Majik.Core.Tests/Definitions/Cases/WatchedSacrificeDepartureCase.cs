using Majik.Core.CardData;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.10a, 701.21a. The test marks both the factory original and its copy as tokens.
// They see their own sacrifice if the printed noun includes them.
internal sealed class WatchedSacrificeDepartureCase : DepartureCase.LineRule
{
    internal override DepartureFirings? Match(string face, string line)
    {
        const string Head = "Whenever you sacrifice ";
        if (!line.StartsWith(Head, StringComparison.Ordinal) || !GeneratedCardInventory.Contains(face)
            || EmbeddedCardRepository.Shared.GetByName(face) is not { } card) return null;
        var comma = line.IndexOf(',', Head.Length);
        if (comma < 0) return null;
        var subject = line[Head.Length..comma];
        var printedTypes = card.TypeLine.Split(' ');
        var qualifies = subject switch
        {
            "a permanent" or "a token" => true,
            "a creature" => printedTypes.Contains("Creature"),
            "an artifact" => printedTypes.Contains("Artifact"),
            "an artifact or creature" or "a creature or artifact" =>
                printedTypes.Contains("Artifact") || printedTypes.Contains("Creature"),
            _ => DepartureText.NamesSelf(face, subject),
        };
        return qualifies ? new(0, 1, 0) : null;
    }
}
