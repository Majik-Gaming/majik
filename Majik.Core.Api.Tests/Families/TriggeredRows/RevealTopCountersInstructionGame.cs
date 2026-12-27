using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealTopCountersInstructionGame : TriggerInstructionGame
{
    internal override string Id => "reveal-top-counters";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at.CannotChangeSource ?? (at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: true) : null);
    internal override IReadOnlyList<string> Words =>
        [RevealTopCountersInAGameTests.DrawFirst, RevealTopCountersInAGameTests.CountersFirst];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) => Stock(game);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var before = source.Counters.Count(CounterType.PlusOnePlusOne);
        var libraries = game.Players.Select(player => player.Zones.Library.CardsView.ToArray()).ToArray();
        return times =>
        {
            Assert.Equal(times * libraries.Length, reveals.Count);
            Assert.Equal(reveals.Select(e => e.Card), draws.Select(e => e.Card));
            Assert.Equal(before + libraries.Sum(library => library.Take(times).Count(card => card.Name == "Grizzly Bears")), source.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }

    internal static void Stock(TestGame game)
    {
        foreach (var player in game.Players)
            LookAndTakeEffectGame.Stock(game, player, ["Grizzly Bears"]);
    }
}
