using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapGroupEffectGame : TriggeredEffectGame
{
    private sealed record Board(Permanent[] Cards, Func<Permanent?> Source, IReadOnlyList<PermanentTappedEvent> Taps);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, Board> _boards = [];
    internal override string Id => TapGroupSpellGame.Partition;
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "tap all creatures your opponents control");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith("tap all ", StringComparison.Ordinal) && !effect.Contains('.') && !effect.Contains(" then ", StringComparison.Ordinal)
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        // The trigger fixture already supplies legendary creatures on both boards.
        var extras = TapGroupBoard.Place(game, includeLegend: false);
        var legends = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(card => CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary));
        _boards.Add(game, new([.. extras, .. legends], source, game.Record<PermanentTappedEvent>()));
        if (TapGroupBoard.Aims(words.OwnWords!))
            for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([game.Players.First(p => p != you)]);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var target = game.Players.First(p => p != you);
        var board = _boards.GetValue(game, _ => throw new InvalidOperationException("Tap board was not arranged."));
        foreach (var permanent in board.Cards)
            if (permanent.IsPresentOnBattlefield)
                Assert.Equal(firings > 0 && TapGroupBoard.Picks(words.OwnWords!, permanent, board.Source(), you, target), permanent.IsTapped);
        // "Other" excludes the entrant from the tap. An entrant can arrive tapped without a tap event (CR 110.5b).
        if (words.OwnWords == "tap all other creatures" && words.Trigger == "When ~ enters"
            && board.Source() is { IsPresentOnBattlefield: true } source)
            Assert.DoesNotContain(board.Taps, tap => tap.Permanent == source);
    }
}
