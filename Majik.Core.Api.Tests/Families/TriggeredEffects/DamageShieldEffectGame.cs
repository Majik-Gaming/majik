using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DamageShieldEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, Scene> _scenes = [];
    private readonly ConditionalWeakTable<Snapshot, Dictionary<object, int>> _observed = [];
    private sealed record Scene(Func<Permanent?> Source, object? Target, Dictionary<object, int> Before);

    internal override string Id => DamageShieldWords.Row;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", DamageShieldWords.Example);

    internal override TriggeredWords? Read(string trigger, string effect) => DamageShieldWords.Read(effect) is null
        ? null : new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
        };

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var target = DamageShieldWords.Read(words.OwnWords!)!.Arrange(game, you);
        _scenes.AddOrUpdate(game, new(source, target, Pools(game)));
        if (target is not null)
            for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([target]);
    }

    internal override void Observe(TestGame game, Snapshot seats) => _observed.AddOrUpdate(seats, Pools(game));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.True(_scenes.TryGetValue(game, out var scene));
        if (!_observed.TryGetValue(now, out var after)) after = Pools(game);
        var printed = DamageShieldWords.Read(words.OwnWords!)!;
        var source = scene.Source();
        foreach (var (recipient, pool) in after)
        {
            var added = printed.Names(recipient, you, source, scene.Target) ? firings * printed.Pool(game, you, source) : 0;
            Assert.Equal(scene.Before.GetValueOrDefault(recipient) + added, pool);
        }
    }

    private static Dictionary<object, int> Pools(TestGame game) =>
        DamageShieldWords.Stock(game).ToDictionary(recipient => recipient,
            recipient => DamageShieldWords.Prevented(game, recipient, combat: true));
}
