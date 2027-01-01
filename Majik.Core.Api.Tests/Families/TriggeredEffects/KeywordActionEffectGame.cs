using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal abstract class FixedKeywordActionEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, IReadOnlyList<KeywordActionEvent>> _events = [];
    private readonly ConditionalWeakTable<TestGame, IReadOnlyList<RingTemptedEvent>> _temptations = [];
    private readonly ConditionalWeakTable<Permanent, GameEvent> _affected = [];
    private sealed record Position(int Actions, int Temptations);
    private readonly ConditionalWeakTable<Snapshot, Position> _positions = [];

    internal override TriggeredWords? Read(string trigger, string effect) =>
        FixedKeywordWords.Read(effect) is { } action && (action.Target is not null) == Aims
        && action.Game.TriggerWords.Count > 0 && action.Game is not (VentureKeywordGame or InitiativeKeywordGame)
        ? new(trigger, action.Target is { } target ? "target " + target : "~", 0, 0, [], null, 0, [])
            { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        FixedKeywordWords.Read(words.OwnWords!)!.Arrange(game, you);
        _events.AddOrUpdate(game, game.Record<KeywordActionEvent>());
        _temptations.AddOrUpdate(game, game.Record<RingTemptedEvent>());
    }

    internal override bool ChangesUnnamed(Permanent permanent) => _affected.TryGetValue(permanent, out _);

    internal override void Observe(TestGame game, Snapshot seats) =>
        _positions.Add(seats, new(_events.TryGetValue(game, out var receipts) ? receipts.Count : 0,
            _temptations.TryGetValue(game, out var tempted) ? tempted.Count : 0));

    internal override int DrawsFor(TriggeredWords words)
    {
        var action = FixedKeywordWords.Read(words.OwnWords!)!;
        return action.Game.Draws(action.Count);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var expected = FixedKeywordWords.Read(words.OwnWords!)!;
        Assert.True(_events.TryGetValue(game, out var receipts));
        Assert.True(_positions.TryGetValue(was, out var before));
        Assert.True(_positions.TryGetValue(now, out var after));
        // CR 701.54d: a temptation publishes its own event, and none of the keyword actions'.
        if (expected.Game is RingKeywordGame)
        {
            Assert.True(_temptations.TryGetValue(game, out var all));
            var tempted = all!.Skip(before!.Temptations).Take(after!.Temptations - before.Temptations).ToArray();
            Assert.Equal(firings * expected.Repetitions, tempted.Length);
            foreach (var temptation in tempted)
            {
                Assert.Same(you, temptation.Player);
                if (temptation.Chosen is { } bearer) _affected.AddOrUpdate(bearer, temptation);
            }

            return;
        }

        var actions = receipts!.Skip(before!.Actions).Take(after!.Actions - before.Actions)
            .Where(receipt => receipt.Action == expected.Game.Id).ToArray();
        Assert.Equal(firings * expected.Repetitions, actions.Length);
        foreach (var action in actions)
        {
            Assert.Same(you, action.Player);
            Assert.Equal(expected.Count, action.Amount);
            if (Aims) Assert.Contains(Assert.IsAssignableFrom<Permanent>(Assert.Single(action.Objects)), named);
            expected.Game.CheckObjects(action);
            foreach (var affected in action.Objects.OfType<Permanent>())
                _affected.AddOrUpdate(affected, action);
        }
    }
}

internal sealed class UnaimedKeywordActionEffectGame : FixedKeywordActionEffectGame
{
    internal override string Id => "fixed-keyword-action";
    internal override (string Trigger, string Effect) Example => ("When ~ dies", "amass Goblins 4");
}

internal sealed class AimedKeywordActionEffectGame : FixedKeywordActionEffectGame
{
    internal override string Id => "fixed-keyword-action-target";
    internal override bool Aims => true;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "target creature you control connives");
}
