using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A counted amount in the whole-card games of a triggered line (<see cref="CountedWords"/>). The number is the
/// board's when the ability has resolved, unless the words change what they count (<see cref="CountedWords.IsTakenBefore"/>).</summary>
internal sealed class CountedAmountEffectGame : TriggeredEffectGame
{
    private sealed record Witness(CountedWords Count, Player? Target, IReadOnlyList<CardMovedEvent> Moves)
    {
        internal int Amount { get; set; }
    }

    private readonly PerGame<Witness> _games = new();

    internal override string Id => "counted-amount";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you gain 2 life for each Shrine you control");

    internal override TriggeredWords? Read(string trigger, string effect) => CountedWords.Of(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var count = CountedWords.Of(words.OwnWords!)!;
        count.Arrange(game);
        if (count.ReadsSourceBody && source() is { } bearer) ObjectAmountWitness.SeparateBody(game, bearer);
        var target = count.TargetsPlayer ? InstructionGame.Opponent(game, you) : null;
        if (target is not null)
            game.Script(you).OtherTargets = request =>
            {
                var expected = game.Players.Where(seat => seat.IsInGame
                    && (!count.TargetsOpponent || game.Game.AreOpponents(you.Id, seat.Id)));
                // The independent post-resolution check also rejects a mutant that changes the recipient.
                Assert.True(request.LegalCandidates.OfType<Player>().ToHashSet().SetEquals(expected));
                return [target];
            };
        _games[game] = new(count, target, count.ReadsSourceBody ? game.Record<CardMovedEvent>() : []);
    }

    internal void PrepareAmount(TestGame game, Player you, Permanent? source, Permanent? entrant = null)
    {
        var witness = _games[game];
        var count = witness.Count;
        var body = count.ReadsEntrant ? entrant : source;
        witness.Amount = count.ReadsSourceBody && body is { IsPresentOnBattlefield: false }
            && witness.Moves.LastOrDefault(move => ReferenceEquals(move.Card, body)
                && move.FromZone == ZoneType.Battlefield)?.Departed is { } last
            ? count.Body(last.Power, last.Toughness)
            : count.ReadsEntrant && body is null ? 0
            : count.Count(game, you, body);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var witness = _games[game];
        // A permanent that died before the ability resolved is not counted: Tishana enters as a 0/0 with an empty hand (CR 704.5f).
        var change = witness.Count.Does(witness.Count.IsTakenBefore
            ? witness.Amount : witness.Count.Count(game, you, named.FirstOrDefault()));
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var player = game.Players[seat];
            var life = witness.Count.LifeChange(game, you, player, witness.Target, change);
            Assert.Equal(was[seat].Hand.Count + (player == you ? change.Drawn * firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + life * firings, now[seat].Life);
        }
    }
}
