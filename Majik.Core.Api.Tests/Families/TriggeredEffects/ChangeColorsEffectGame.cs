using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ChangeColorsEffectGame : TriggeredEffectGame
{
    internal override string Id => "change-colors";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "target creature becomes red until end of turn");
    internal override bool Aims => true;

    private readonly ConditionalWeakTable<TestGame, Observation> _board = [];

    internal override TriggeredWords? Read(string trigger, string effect) =>
        ColorChangeWitness.Read(effect) is { Target: { } target }
            ? new(trigger, "target " + target, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var color = ColorChangeWitness.Read(words.OwnWords!)!;
        foreach (var player in game.Players)
            for (var firing = 0; firing < 4; firing++) color.Queue(game, player);
        var targets = named.ToHashSet();
        _board.AddOrUpdate(game, new(game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Select(card => (targets.Contains(card), color.Watch(card))).ToArray()));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (!_board.TryGetValue(game, out var board)) return;
        foreach (var (selected, watch) in board.Watches)
            Assert.Equal(watch.Expected(selected ? firings : 0), watch.Seen());
    }

    private sealed record Observation(IReadOnlyList<(bool Selected, (Func<string> Seen, Func<int, string> Expected) Watch)> Watches);
}
