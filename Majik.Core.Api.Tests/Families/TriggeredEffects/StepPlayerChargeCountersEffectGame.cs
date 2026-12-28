using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class StepPlayerChargeCountersEffectGame : TriggeredEffectGame
{
    private const string Words = "put a charge counter on ~ for each untapped land that player controls";

    internal override string Id => "step-player-charge-counters";
    internal override (string Trigger, string Effect) Example => (EachPlayerStepEventGame.End, Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger is EachPlayerStepEventGame.Draw or EachPlayerStepEventGame.End && effect == Words
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        game.Place(you, "Island");
        var active = game.Players.Last(seat => seat != you);
        game.Place(active, "Forest");
        game.Place(active, "Forest");
        ((Permanent)game.Place(active, "Forest")).Tap();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (named.Count == 0) return;

        var source = Assert.Single(named);
        var active = game.Players.Last(seat => seat != you);
        var lands = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .Count(card => card.Controller == active && card is Permanent { IsPresentOnBattlefield: true, IsTapped: false }
                && CurrentCharacteristics.HasType(card, CardType.Land));
        Assert.Equal(lands * firings * (words.Doubler == source.Controller ? 2 : 1), source.Counters.Count(CounterType.Charge));
    }
}
