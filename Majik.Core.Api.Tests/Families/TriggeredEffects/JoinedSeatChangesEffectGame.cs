using System.Runtime.CompilerServices;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The joined player instructions the ordinary triggered witness has no names for (CR 608.2c).</summary>
internal sealed class JoinedSeatChangesEffectGame : TriggeredEffectGame
{
    private sealed record EffectTrace(Player You, Func<Permanent?> Source)
    {
        public Action<int>? Check { get; set; }
    }

    private readonly ConditionalWeakTable<TestGame, EffectTrace> _traces = [];

    internal override string Id => "joined-seat-changes";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "target opponent loses 2 life and you gain 2 life");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        !WholeHandRedrawPhrase.Starts(effect)
        && JoinedInstructionObservation.Read(effect) is { } expected
        && (expected.Discards || (effect.Contains("target ", StringComparison.Ordinal) || effect.Contains(" deals ", StringComparison.Ordinal))
            && (expected.SeatChangesOnly || expected.SeatChangesWithPredefinedTokens))
            ? new(trigger, "", 0, 0, [], null, 0, [])
                { Own = this, OwnWords = effect, Draws = expected.Draws, Gains = expected.Gains, Looks = expected.Looks }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var phrase = words.OwnWords!;
        var expected = JoinedInstructionObservation.Read(phrase)!;
        if (expected.Discards) DiscardInstructionGame.FillHands(game);
        if (expected.CreatesTokens || expected.Discards) _traces.AddOrUpdate(game, new(you, source));
        if (!expected.TargetsPlayer) return;
        var foe = InstructionGame.Opponent(game, you);
        game.Script(you).OtherTargets = request =>
        {
            var opponentsOnly = phrase.Contains("target opponent", StringComparison.Ordinal);
            var offered = request.LegalCandidates.OfType<Player>().ToHashSet();
            Assert.True(offered.SetEquals(game.Players.Where(seat => seat.IsInGame && (!opponentsOnly || seat != you))));
            return [foe];
        };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        if (_traces.TryGetValue(game, out var trace))
            trace.Check = JoinedInstructionObservation.Read(words.OwnWords!)!.WatchFirings(game, trace.You,
                Assert.IsAssignableFrom<Permanent>(trace.Source()), InstructionGame.Opponent(game, trace.You),
                tokenMultiplier: words.Doubler == trace.You ? 2 : 1);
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
        if (_traces.TryGetValue(game, out var trace)) trace.Check!(firings);
        var expected = JoinedInstructionObservation.Read(words.OwnWords!)!;
        if (expected.Discards) return;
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
