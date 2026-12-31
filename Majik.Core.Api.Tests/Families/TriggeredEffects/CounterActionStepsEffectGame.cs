using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounterActionStepsEffectGame : TriggeredEffectGame
{
    private sealed record Scene(IReadOnlyList<KeywordActionEvent> Events, Player You);
    private sealed record Moment(int EventCount, int Tapped);
    private readonly ConditionalWeakTable<TestGame, Scene> _scenes = [];
    private readonly ConditionalWeakTable<Snapshot, Moment> _moments = [];
    private readonly ConditionalWeakTable<Permanent, KeywordActionEvent> _affected = [];
    private const string Tapped = "bolster X, where X is the number of tapped creatures you control";
    private const string Counters = "it endures X, where X is the number of counters on ~";
    private const string Each = "each opponent blights 1";
    private const string Draw = "draw a card and blight 1";
    private const string Lose = "you lose 1 life and ~ endures 1";

    internal override string Id => "counter-action-steps";
    internal override (string Trigger, string Effect) Example => ("At the beginning of your end step", Tapped);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is Tapped or Counters or Each or Draw or Lose
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (words.OwnWords == Each)
            foreach (var opponent in game.Players.Where(player => player != you)) game.Place(opponent, "Hill Giant");
        if (words.OwnWords == Tapped)
        {
            ((Permanent)game.Place(you, "Ornithopter")).Tap();
            ((Permanent)game.Place(you, "Grizzly Bears")).Tap();
            ((Permanent)game.Place(game.Players.First(player => player != you), "Hill Giant")).Tap();
        }
        if (words.OwnWords == Counters && source() is { } warden)
        {
            CountersService.Add(warden, CounterType.PlusOnePlusOne);
            CountersService.Add(warden, CounterType.Charge, 2);
        }
        if (words.OwnWords == Draw)
        {
            game.Place(you, "Hill Giant");
            for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Library);
        }
        var script = game.Script(you);
        var fallback = script.OtherDeclarativeYesNoAnswer;
        script.OtherDeclarativeYesNoAnswer = prompt =>
            prompt.Contains("white Spirit", StringComparison.Ordinal) ? true : fallback?.Invoke(prompt);
        _scenes.AddOrUpdate(game, new(game.Record<KeywordActionEvent>(), you));
    }

    internal override bool ChangesUnnamed(Permanent permanent) => _affected.TryGetValue(permanent, out _);

    internal override void Observe(TestGame game, Snapshot seats)
    {
        if (!_scenes.TryGetValue(game, out var scene)) return;
        var tapped = scene.You.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsPresentOnBattlefield && card.IsEffectivelyCreature() && card.IsTapped);
        _moments.Add(seats, new(scene.Events.Count, tapped));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.True(_scenes.TryGetValue(game, out var scene));
        Assert.True(_moments.TryGetValue(was, out var before));
        Assert.True(_moments.TryGetValue(now, out var after));
        var text = words.OwnWords!;
        var expectedAction = text == Tapped ? "bolster" : text is Each or Draw ? "blight" : "endure";
        var amount = text == Tapped ? before.Tapped : text == Counters ? 3 : 1;
        Assert.True(amount > 0);
        var received = scene.Events.Skip(before.EventCount).Take(after.EventCount - before.EventCount).ToArray();
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var player = game.Players[seat];
            var expected = (text == Each ? seat != mine : seat == mine) ? firings : 0;
            var actions = received.Where(acted => acted.Player == player).ToArray();
            Assert.Equal(expected, actions.Length);
            foreach (var acted in actions)
            {
                Assert.Equal(expectedAction, acted.Action);
                Assert.Equal(amount, acted.Amount);
                var recipient = Assert.IsAssignableFrom<Permanent>(Assert.Single(acted.Objects));
                _affected.AddOrUpdate(recipient, acted);
            }
            Assert.Equal(was[seat].Life - (seat == mine && text == Lose ? firings : 0), now[seat].Life);
            Assert.Equal(was[seat].Hand.Count + (seat == mine && text == Draw ? firings : 0), now[seat].Hand.Count);
        }
    }
}
