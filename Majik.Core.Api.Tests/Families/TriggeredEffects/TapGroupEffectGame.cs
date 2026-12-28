using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapGroupEffectGame : TriggeredEffectGame
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, Permanent[]> _boards = [];
    internal override string Id => TapGroupSpellGame.Partition;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "tap all creatures your opponents control");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith("tap all ", StringComparison.Ordinal) && !effect.Contains('.') && !effect.Contains(" then ", StringComparison.Ordinal)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        _boards.Add(game, TapGroupBoard.Place(game));
        if (TapGroupBoard.Aims(words.OwnWords!))
            for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([game.Players.First(p => p != you)]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var target = game.Players.First(p => p != you);
        foreach (var permanent in _boards.GetValue(game, _ => throw new InvalidOperationException("Tap board was not arranged.")))
            if (permanent.IsPresentOnBattlefield && TapGroupBoard.Picks(words.OwnWords!, permanent, null, you, target))
                Assert.Equal(firings > 0, permanent.IsTapped);
    }
}
