using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounterThenRevealFirstLandInstructionGame : TriggerInstructionGame
{
    internal const string Example = "put a +1/+1 counter on it, then " + AttackRevealFirstLandInstructionGame.Example;

    internal override string Id => CounterThenRevealFirstLandRow.Name;
    internal override IReadOnlyList<string> Words => [Example];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntersOrAttacksEventGame ? null
            : "CR 603.2c, 608.2c: the ordered pair is proved on the permanent from either watched event.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        AttackRevealFirstLandInstructionGame.Stock(game, you);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, source, counterAmount: 1);

    internal static Action<int> Watch(TestGame game, Player you, Permanent source, int counterAmount)
    {
        var land = new AttackRevealFirstLandInstructionGame().Watch(game, you, source, Example);
        var counters = game.Record<CounterAddedEvent>();
        var seenBeforeReveal = new List<int>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ => seenBeforeReveal.Add(counters.Count));
        return times =>
        {
            land(times);
            var placement = Assert.Single(counters);
            Assert.Equal(CounterType.PlusOnePlusOne, placement.CounterType);
            Assert.Equal(counterAmount, placement.Amount);
            Assert.Same(you, placement.Controller);
            Assert.NotSame(source, placement.Target);
            Assert.True(game.Game.Commanders.IsCommander(placement.Target));
            Assert.All(seenBeforeReveal, count => Assert.Equal(1, count));
        };
    }
}
