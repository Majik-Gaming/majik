namespace Majik.Core.Api.Tests.Families;

internal static class GraveyardExileFixtures
{
    internal static int Count(string words) =>
        words.Contains("up to four ", StringComparison.Ordinal) ? 4
        : words.Contains("up to three ", StringComparison.Ordinal) ? 3
        : words.Contains("up to two ", StringComparison.Ordinal) ? 2 : 1;

    internal static (string Good, string? Decoy) Cards(string words) => words switch
    {
        _ when words.Contains("permanent card with mana value 3 or less", StringComparison.Ordinal) => ("Grizzly Bears", "Hill Giant"),
        _ when words.Contains("land cards", StringComparison.Ordinal) => ("Forest", "Grizzly Bears"),
        _ when words.Contains("historic card", StringComparison.Ordinal) => ("Sol Ring", "Grizzly Bears"),
        _ when words.Contains("artifact card", StringComparison.Ordinal) => ("Sol Ring", "Grizzly Bears"),
        _ when words.Contains("creature card", StringComparison.Ordinal) => ("Grizzly Bears", "Forest"),
        _ when words.Contains("instant or sorcery card", StringComparison.Ordinal) => ("Divination", "Grizzly Bears"),
        _ => ("Grizzly Bears", null),
    };
}
