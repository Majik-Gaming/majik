using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DungeonEffectGame : TriggeredEffectGame
{
    private sealed record Events(IReadOnlyList<VentureMarkerMovedEvent> Moved, IReadOnlyList<InitiativeTakenEvent> Taken);
    private sealed record Counts(int Moved, int Taken);
    private readonly ConditionalWeakTable<TestGame, Events> _events = [];
    private readonly ConditionalWeakTable<Snapshot, Counts> _counts = [];

    internal override string Id => "dungeon-effect";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you take the initiative");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        FixedKeywordWords.Read(effect)?.Game is VentureKeywordGame or InitiativeKeywordGame
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        DungeonGameBoard.Arrange(game);
        _events.AddOrUpdate(game, new(game.Record<VentureMarkerMovedEvent>(), game.Record<InitiativeTakenEvent>()));
    }

    internal override void Observe(TestGame game, Snapshot seats)
    {
        if (_events.TryGetValue(game, out var events))
            _counts.AddOrUpdate(seats, new(events.Moved.Count, events.Taken.Count));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var before = _counts.GetValue(was, _ => new(0, 0));
        var after = _counts.GetValue(now, _ => new(0, 0));
        var events = _events.GetValue(game, _ => throw new InvalidOperationException("The dungeon game was not arranged."));
        if (words.OwnWords == "you take the initiative")
            Assert.Equal(firings, events.Taken.Skip(before.Taken).Take(after.Taken - before.Taken).Count(e => e.Taker == you));
        else
            Assert.Equal(firings, events.Moved.Skip(before.Moved).Take(after.Moved - before.Moved).Count(e => e.Player == you));
        SameSeats(was, now);
    }
}
