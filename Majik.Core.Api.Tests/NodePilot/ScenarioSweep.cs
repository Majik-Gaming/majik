using FluentAssertions;
using Majik.TestSupport;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>The generated scenarios of line-shape proof design 4.6: one per-card game of every card of a family, or of one of
/// its partitions, under one <see cref="Variant"/>. Every failing card is reported, not only the first.</summary>
internal static class ScenarioSweep
{
    internal static async Task<bool> Run(
        string label, IReadOnlyList<string> cards, Variant variant, Func<string, Variant, Task> play, ITestOutputHelper output,
        Func<string, Variant, Task>? playWithoutLine = null)
    {
        cards.Should().NotBeEmpty($"{label} has a card to play: a sweep of none proves nothing");
        var every = cards;
        cards = CardFilter.IsReleaseCheck ? CardFilter.ForReleaseChecks().Of(every, card => card)
            : CardFilter.Current.OfOrFirst(every, card => card);
        if (cards.Count == 0)
        {
            output.WriteLine($"{CardFilter.NoMatchingCard} for {label} {variant}");
            return false;
        }
        if (CardFilter.Current.IsActive) output.WriteLine($"{label} {variant}: filtered to {cards.Count} of {every.Count} cards");
        var games = Table.CountGames();
        var failed = new List<string>();
        foreach (var card in cards)
        {
            try { await play(card, variant); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                var message = e.Message.ReplaceLineEndings(" ");
                failed.Add($"{card}: {(message.Length > 260 ? message[..260] : message)}");
            }
        }
        output.WriteLine($"{label} {variant}: {cards.Count} cards, {games.Value} games, pass={cards.Count - failed.Count}, " +
            $"fail={failed.Count}");
        foreach (var failure in failed) output.WriteLine(failure);
        failed.Should().BeEmpty();
        if (playWithoutLine is not null)
        {
            var exemplar = CardFilter.IsReleaseCheck ? cards[0] : every[0];
            var failedWithoutLine = await Families.FamilyAudit.AssertionFails(() => playWithoutLine(exemplar, variant));
            Xunit.Assert.True(failedWithoutLine,
                $"{label} {variant}: the game assertion for {exemplar} still passes without the printed line.");
        }
        return true;
    }
}
