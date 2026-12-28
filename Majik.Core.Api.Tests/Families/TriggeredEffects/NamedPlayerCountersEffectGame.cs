using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class NamedPlayerCountersEffectGame : TriggeredEffectGame
{
    internal override string Id => "source-counters/named-player";

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~ deals combat damage to a player", NamedPlayerCountersInAGameTests.Counters);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Example.Trigger && effect == Example.Effect
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var player in game.Players.Where(seat => seat != you))
            game.Place(player, "Forest");
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (named.Count == 0) return;
        var source = Assert.Single(named);
        var damaged = Assert.Single(game.Players, seat => game.Services.TurnState.WasDealtDamageBy(seat, source.Ref, combat: true));
        var lands = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .Count(card => ReferenceEquals(card.Controller, damaged) && CurrentCharacteristics.HasType(card, CardType.Land));
        Assert.Equal(lands * firings * (words.Doubler == source.Controller ? 2 : 1),
            source.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
