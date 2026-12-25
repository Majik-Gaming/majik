using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A counted amount in the whole-card games of a triggered line (<see cref="CountedWords"/>). Nothing these words
/// do changes what they count, so the number is the board's when the ability has resolved.</summary>
internal sealed class CountedAmountEffectGame : TriggeredEffectGame
{
    internal override string Id => "counted-amount";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you gain 2 life for each Shrine you control");

    internal override TriggeredWords? Read(string trigger, string effect) => CountedWords.Of(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        CountedWords.Of(words.OwnWords!)!.Arrange(game);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var counted = CountedWords.Of(words.OwnWords!)!;
        // The words target nothing, so what the games name for "~" is the source while it is on the battlefield.
        var (drawn, yours, theirs) = counted.Does(counted.Count(game, you, named.FirstOrDefault()));
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? drawn * firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + (seat == mine ? yours : theirs) * firings, now[seat].Life);
        }
    }
}
