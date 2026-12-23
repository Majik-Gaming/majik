using Majik.Core.Api.Tests.Families;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// How a whole-card game plays the lines of a family: the games the family's proof already has, on a real card by name. A
/// class marked <see cref="PlaysFamilyAttribute"/> gives one as <c>public static IPlaysLine LineGame</c>. No list of line
/// kinds exists beside the families: <see cref="WholeCardInAGame"/> finds the class from the citation in the card's record.
/// </summary>
public interface IPlaysLine
{
    /// <summary>Whether the games declare what the rules refuse, or answer a question that faults, and assert it.</summary>
    bool ExpectsContainedFaults { get; }

    /// <summary>Whether the games can play the family's line on <paramref name="card"/>: a game written for one reading of a
    /// family cannot play the others, whose cards stay on the list of the cards not played.</summary>
    bool CanPlay(string card) => true;

    /// <summary>Plays every one of <paramref name="lines"/>, the family's lines on <paramref name="card"/>, and fails when
    /// one does not do what it says. The lines are given together so that a game may show them on one object.</summary>
    Task Play(string card, IReadOnlyList<FoundLine> lines);
}

/// <summary>A family's <see cref="IPlaysLine"/> made of the method its own theory calls.</summary>
public sealed class CardLineGame : IPlaysLine
{
    private readonly Func<string, IReadOnlyList<FoundLine>, Task> _play;

    private readonly Func<string, bool>? _canPlay;

    public CardLineGame(Func<string, IReadOnlyList<FoundLine>, Task> play, bool containedFaults = false,
        Func<string, bool>? canPlay = null) =>
        (_play, ExpectsContainedFaults, _canPlay) = (play, containedFaults, canPlay);

    /// <summary>A game of one card that plays all the family's lines on it.</summary>
    public static CardLineGame OfCard(Func<string, Task> play, bool containedFaults = false, Func<string, bool>? canPlay = null) =>
        new((card, _) => play(card), containedFaults, canPlay);

    public bool CanPlay(string card) => _canPlay?.Invoke(card) ?? true;

    public bool ExpectsContainedFaults { get; }

    public Task Play(string card, IReadOnlyList<FoundLine> lines) => _play(card, lines);
}

/// <summary>The output helper of a theory class whose method a line game calls: the sweeps that write to it are not run.</summary>
internal sealed class NoOutput : Xunit.Abstractions.ITestOutputHelper
{
    public void WriteLine(string message) { }

    public void WriteLine(string format, params object[] args) { }
}
