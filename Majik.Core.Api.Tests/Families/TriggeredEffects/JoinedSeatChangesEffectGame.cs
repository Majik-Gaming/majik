using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The joined player instructions the ordinary triggered witness has no names for (CR 608.2c).</summary>
internal sealed class JoinedSeatChangesEffectGame : TriggeredEffectGame
{
    internal override string Id => "joined-seat-changes";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "target opponent loses 2 life and you gain 2 life");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        (effect.Contains("target ", StringComparison.Ordinal) || effect.Contains(" deals ", StringComparison.Ordinal))
        && JoinedInstructionObservation.Read(effect) is { SeatChangesOnly: true } expected
            ? new(trigger, "", 0, 0, [], null, 0, [])
                { Own = this, OwnWords = effect, Draws = expected.Draws, Gains = expected.Gains, Looks = expected.Looks }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var phrase = words.OwnWords!;
        if (JoinedInstructionObservation.Read(phrase) is not { TargetsPlayer: true }) return;
        var foe = InstructionGame.Opponent(game, you);
        game.Script(you).OtherTargets = request =>
        {
            var opponentsOnly = phrase.Contains("target opponent", StringComparison.Ordinal);
            var offered = request.LegalCandidates.OfType<Player>().ToHashSet();
            Assert.True(offered.SetEquals(game.Players.Where(seat => seat.IsInGame && (!opponentsOnly || seat != you))));
            return [foe];
        };
    }

    internal override int[] DamageTo(TestGame game, Player you, TriggeredWords words)
    {
        var expected = JoinedInstructionObservation.Read(words.OwnWords!)!;
        var foe = InstructionGame.Opponent(game, you);
        return [.. game.Players.Select(seat => expected.SeatDelta(game, you, seat, foe).Damage)];
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var expected = JoinedInstructionObservation.Read(words.OwnWords!)!;
        var foe = InstructionGame.Opponent(game, you);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var delta = expected.SeatDelta(game, you, game.Players[seat], foe);
            Assert.Equal(was[seat].Life + delta.Life * firings, now[seat].Life);
            Assert.Equal(was[seat].Hand.Count + delta.Draws * firings, now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - delta.Draws * firings, now[seat].Library);
        }
    }
}
