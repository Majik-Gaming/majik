using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawInstructionGame : TriggerInstructionGame
{
    internal override string Id => "draw";

    internal override IReadOnlyList<string> Words =>
        ["draw a card", "draw two cards", "you may draw a card", "draw that many cards", "you may draw that many cards"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var eventAmount = words.EndsWith("that many cards", StringComparison.Ordinal);
        var amount = eventAmount ? game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            .Concat(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>())
            .Where(firing => firing.Source == source)
            .Sum(firing => firing.TriggeringAmount ?? throw new InvalidOperationException("The event must supply an amount.")) : Number(words);
        if (eventAmount) Assert.True(amount > 0);
        return times =>
        {
            // The actor of an entry keeps no card in hand: what entered left it.
            var count = eventAmount && times > 0 ? amount : times * amount;
            foreach (var (seat, hand) in before) Assert.Equal(hand + (seat == you ? count : 0), seat.Zones.Hand.GetCards().Count());
        };
    }
}
