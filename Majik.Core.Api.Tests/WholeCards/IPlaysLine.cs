using Majik.Core.Api.Tests.Families;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// How a whole-card game plays the lines of a family: the games the family's proof already has, on a real card by name. A
/// class marked <see cref="PlaysFamilyAttribute"/> gives one as <c>public static IPlaysLine LineGame</c>. No list of line
/// kinds exists beside the families: <see cref="WholeCardInAGame"/> finds the class from the citation in the card's record.
/// </summary>
public interface IPlaysLine
{
    /// <summary>Whether a card with this line is one the kit plays whole. A card is played when any of its lines says so,
    /// and then every line of it is played.</summary>
    bool SelectsCard(FoundLine line);

    /// <summary>Whether the games declare what the rules refuse, or answer a question that faults, and assert it.</summary>
    bool ExpectsContainedFaults { get; }

    /// <summary>Plays every one of <paramref name="lines"/>, the family's lines on <paramref name="card"/>, and fails when
    /// one does not do what it says. The lines are given together so that a game may show them on one object.</summary>
    Task Play(string card, IReadOnlyList<FoundLine> lines);
}

/// <summary>A family's <see cref="IPlaysLine"/> made of the method its own theory calls.</summary>
public sealed class CardLineGame : IPlaysLine
{
    private readonly Func<string, IReadOnlyList<FoundLine>, Task> _play;
    private readonly Func<FoundLine, bool> _selects;

    public CardLineGame(Func<string, IReadOnlyList<FoundLine>, Task> play, Func<FoundLine, bool>? selects = null,
        bool containedFaults = false) =>
        (_play, _selects, ExpectsContainedFaults) = (play, selects ?? (_ => false), containedFaults);

    /// <summary>A game of one card that plays all the family's lines on it.</summary>
    public static CardLineGame OfCard(Func<string, Task> play, Func<FoundLine, bool>? selects = null, bool containedFaults = false) =>
        new((card, _) => play(card), selects, containedFaults);

    public bool ExpectsContainedFaults { get; }

    public bool SelectsCard(FoundLine line) => _selects(line);

    public Task Play(string card, IReadOnlyList<FoundLine> lines) => _play(card, lines);
}

/// <summary>The output helper of a theory class whose method a line game calls: the sweeps that write to it are not run.</summary>
internal sealed class NoOutput : Xunit.Abstractions.ITestOutputHelper
{
    public void WriteLine(string message) { }

    public void WriteLine(string format, params object[] args) { }
}
