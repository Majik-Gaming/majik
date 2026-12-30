using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PermanentRiderEffectGame : TriggeredEffectGame
{
    private sealed record State(bool Tapped, int Power, int Toughness, int Counters, bool[] Keywords);
    private sealed record Scene(PermanentRiderObservation Line, Dictionary<Permanent, State> Before,
        Dictionary<Permanent, State> After);

    private readonly PerGame<Scene> _scenes = new();

    internal override string Id => "permanent-rider";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "tap target creature an opponent controls and put a stun counter on it");

    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        PermanentRiderObservation.Read(effect) is { } line
            ? new(trigger, line.Subject, line.Power, line.Toughness, line.Keywords, line.Counter, line.Counters, [])
                { Own = this, OwnWords = effect }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var line = PermanentRiderObservation.Read(words.OwnWords!)!;
        foreach (var permanent in named) line.Prepare(permanent);
        _scenes[game] = new(line, named.ToDictionary(permanent => permanent, permanent => Read(permanent, line)), []);
    }

    internal override void Observe(TestGame game)
    {
        if (!_scenes.TryGetValue(game, out var scene)) return;
        foreach (var permanent in scene.Before.Keys)
            if (permanent.IsPresentOnBattlefield) scene.After[permanent] = Read(permanent, scene.Line);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (named.Count == 0) return;
        var scene = _scenes[game];
        var line = scene.Line;
        foreach (var permanent in named)
        {
            var before = scene.Before[permanent];
            var after = scene.After[permanent];
            var counters = line.Counters * firings * (words.Doubler == permanent.Controller ? 2 : 1);
            var size = PermanentRiderObservation.SizeChange(line.Counter, counters);
            Assert.Equal(before.Counters + counters, after.Counters);
            Assert.Equal((before.Power + line.Power * firings + size, before.Toughness + line.Toughness * firings + size),
                (after.Power, after.Toughness));
            Assert.Equal(firings > 0 && line.Tapped is { } tapped ? tapped : before.Tapped, after.Tapped);
            Assert.Equal(before.Keywords.Select(had => had || firings > 0), after.Keywords);
        }
        // CR 514.2: only the counters outlast the turn.
        game.Services.Effects.ExpireEndOfTurn();
        foreach (var permanent in named.Where(permanent => permanent.IsPresentOnBattlefield))
        {
            var (before, left) = (scene.Before[permanent], Read(permanent, line));
            var size = PermanentRiderObservation.SizeChange(line.Counter, left.Counters - before.Counters);
            Assert.Equal((before.Power + size, before.Toughness + size), (left.Power, left.Toughness));
            Assert.Equal(before.Keywords, left.Keywords);
        }
    }

    private static State Read(Permanent permanent, PermanentRiderObservation line) =>
        new(permanent.IsTapped, permanent.GetEffectivePower(), permanent.GetEffectiveToughness(),
            line.Counter is { } counter ? permanent.Counters.Count(counter) : 0,
            [.. line.Keywords.Select(permanent.HasEffectiveKeyword)]);
}
