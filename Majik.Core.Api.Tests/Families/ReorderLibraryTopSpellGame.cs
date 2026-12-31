using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReorderLibraryTopSpellGame : BoardSpellGame
{
    internal override string Row => "reorder-library-top";
    internal override string Words => "look at the top five cards of your library, then put them back in any order";

    internal override IEnumerable<string> OtherWords =>
    [
        "look at the top x cards of your library, then put them back in any order",
        "look at the top five cards of target player's library, then put them back in reverse order",
        "look at the top five cards of your library, then put them on the bottom in any order",
        "look at the top five cards of your library, then put them back in any order. shuffle your library",
        "look at the top five cards of your library, then put them back in any order. draw a card",
        "you may look at the top five cards of your library, then put them back in any order",
    ];

    internal override bool TargetsAnOpponent(string words) => TopOrderObserver.TargetsOpponent(words);

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        if (TopOrderObserver.TargetsPlayer(words) || words.Contains("put one of them into your hand", StringComparison.OrdinalIgnoreCase))
        {
            var target = TopOrderObserver.TargetsPlayer(words) ? foe : null;
            var stocked = false;
            var watchers = casters.Select(caster =>
            {
                var observer = new TopOrderObserver(game, caster, words, target, target is not null && casters.Count > 1);
                if (!stocked || target is null) observer.Stock();
                stocked = true;
                observer.Queue();
                return observer.Watch();
            }).ToArray();
            return new(() =>
            {
                foreach (var watch in watchers.Reverse()) watch(1);
                return "looked";
            }, "looked")
            {
                Chosen = target is null ? [] : [target],
                Named = TopOrderObserver.TargetsPlayer(words)
                    ? [.. game.Players.Where(seat => !TopOrderObserver.TargetsOpponent(words) || seat != casters[0])] : null,
            };
        }

        var count = words.Split(' ')[4] switch
        {
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            _ => throw new InvalidOperationException(words),
        };
        var drawn = game.Record<CardDrawnEvent>();
        var expected = casters.Select(caster =>
        {
            var before = caster.Zones.Library.GetCards().ToArray();
            var offered = before.Take(count).ToArray();
            var order = offered.Reverse().ToArray();
            if (offered.Length > 1)
            {
                game.Script(caster).QueueChoice(options =>
                {
                    options.Should().Equal(offered.Cast<object>());
                    return [.. order];
                });
            }
            if (words.EndsWith(". You may shuffle", StringComparison.Ordinal)) game.Script(caster).QueueYesNo(false);
            return OrderOf(order.Concat(before.Skip(count)));
        }).ToArray();

        return new(() => string.Join(" | ", casters.Select(caster => OrderOf(
            drawn.Where(d => d.Player == caster).Select(d => d.Card).Concat(caster.Zones.Library.GetCards())))),
            string.Join(" | ", expected));
    }

    private static string OrderOf(IEnumerable<ICard> cards) => string.Join(",", cards.Select(card => card.InstanceId));
}
