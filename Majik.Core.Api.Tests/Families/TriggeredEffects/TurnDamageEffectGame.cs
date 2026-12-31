using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TurnDamageEffectGame : TriggeredEffectGame
{
    private const string Optional = "you may ";
    private const string CounterFirst = "put a +1/+1 counter on ~ and ";
    private readonly PerGame<Scene> _scenes = new();
    private sealed record Scene(BoardSpellGame.Board Board, Func<Permanent?> Source);
    private readonly ConditionalWeakTable<Snapshot, Observation> _observed = new();
    private sealed record Observation(string Passed, string IfResolved, int Counters, Player? Controller);

    internal override string Id => "turn-damage";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "prevent all damage that would be dealt to artifact creatures this turn");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var optional = effect.StartsWith(Optional, StringComparison.Ordinal);
        var words = optional ? effect[Optional.Length..] : effect;
        var counter = words.StartsWith(CounterFirst, StringComparison.Ordinal);
        if (counter) words = words[CounterFirst.Length..];
        return DamageMatchPhrase.Read(new Phrase(words, Referent: Referent.Source), Grammar.Engine.Start()) is null
            ? null : new(trigger, "~", 0, 0, [], counter ? CounterType.PlusOnePlusOne : null, counter ? 1 : 0, [])
                { Own = this, OwnWords = words, Optional = optional };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var foe = game.Players.First(player => player != you);
        var board = PreventCombatDamageSpellGame.ArrangeDamage(game, [you], foe, words.OwnWords!,
            liveSource: source, preview: true);
        _scenes[game] = new(board, source);
        for (var i = 0; i < 4; i++) board.QueueTargets(game.Script(you));
    }

    internal override void Observe(TestGame game, Snapshot seats)
    {
        if (!_scenes.TryGetValue(game, out var scene)) return;
        scene.Board.Then().GetAwaiter().GetResult();
        var source = scene.Source();
        _observed.AddOrUpdate(seats, new(scene.Board.Observe(), scene.Board.ExpectedResult(),
            source?.Counters.Count(CounterType.PlusOnePlusOne) ?? 0,
            source is { IsPresentOnBattlefield: true } ? source.Controller : null));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var observed = _observed.GetValue(now, _ => throw new InvalidOperationException("The shield was never observed."));
        Assert.Equal(firings == 0 ? observed.IfResolved.Replace('0', '1') : observed.IfResolved, observed.Passed);
        if (words.Counter is not null && _observed.TryGetValue(was, out var before))
        {
            var multiplier = observed.Controller is null ? 0 : observed.Controller == words.Doubler ? 2 : 1;
            Assert.Equal(before.Counters + words.Counters * firings * multiplier, observed.Counters);
        }
    }
}
