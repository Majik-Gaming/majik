namespace Majik.Core.Players.Agents;

/// <summary>
/// #3983 — a "choose a card name" question (CR 201.3).
/// </summary>
/// <param name="Label">What the prompt says ("Pithing Needle: choose a card name").</param>
/// <param name="Suggested">Names the chooser has seen, most likely first: a bot
/// names the first; a person sees them above the search.</param>
/// <param name="NonlandOnly">"a nonland card name": a land's name may not be chosen.</param>
/// <param name="SourceCardName">The card asking.</param>
public sealed record CardNameRequest(
    string Label,
    IReadOnlyList<string> Suggested,
    bool NonlandOnly,
    string? SourceCardName)
{
    /// <summary>What a bot names when <see cref="Suggested"/> has nothing worth naming
    /// (<see cref="Majik.Core.CardData.CardNameChoice.WorthNaming"/>). A person is never shown it.</summary>
    public string BotDefault { get; init; } = string.Empty;

    /// <summary>A legal fallback when naming a card is required (CR 201.4).</summary>
    public string Default { get; init; } = string.Empty;
}
