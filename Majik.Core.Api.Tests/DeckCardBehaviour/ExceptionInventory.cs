using FluentAssertions;

using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The checked-in file of a guard that measures every card of a class in a real
/// game. It lists only the cards whose verdict is not the usual one, so a card
/// that becomes playable and behaves as expected changes no file: most rows the
/// full lists gained were the usual verdict, and each was a red first CI run on a
/// head that had no defect. Every card is still measured, and a card whose verdict
/// becomes unusual, or stops being unusual, still fails until the file says so.
/// </summary>
internal static class ExceptionInventory
{
    /// <param name="measured">One row for each card measured: name, tab, verdict
    /// and any further columns.</param>
    /// <param name="atLeast">Fewer cards than this means the guard lost sight of
    /// its class. A floor, not a count: it does not move as cards are added.</param>
    /// <param name="filter">The cards of a filtered run (<see cref="CardFilter.Current"/> when
    /// none is passed): only their rows of the file are compared, and the floor, which guards the
    /// whole class, is not applied.</param>
    public static void ShouldList(
        string path, string header, string usual, IReadOnlyList<string> measured,
        int atLeast, bool update, string because, CardFilter? filter = null)
    {
        filter ??= CardFilter.Current;
        if (update && filter.IsActive)
            throw new InvalidOperationException($"{CardFilter.Variable} is set: {path} is only written from a run over every card");
        if (!filter.IsActive)
            measured.Count.Should().BeGreaterThanOrEqualTo(atLeast, "the guard still finds the cards of its class");
        var exceptions = filter.Of(measured, Card).Where(row => row.Split('\t')[1] != usual).ToList();
        if (update)
            File.WriteAllLines(path, new[] { header }.Concat(exceptions));
        filter.Of(File.ReadAllLines(path).Where(l => l.Length > 0 && !l.StartsWith('#')), Card).Should().Equal(exceptions, because);
    }

    private static string Card(string row) => row.Split('\t')[0];
}
