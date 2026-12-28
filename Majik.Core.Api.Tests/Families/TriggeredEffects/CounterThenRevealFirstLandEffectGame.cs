using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounterThenRevealFirstLandEffectGame : TriggeredEffectGame
{
    internal override string Id => "counter-then-reveal-first-land";
    internal override (string Trigger, string Effect) Example =>
        (WatchedEntersOrAttacksEventGame.Head, CounterThenRevealFirstLandInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == Example.Trigger && effect == Example.Effect
            ? new(trigger, "it", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal async Task Play(TestGame game, Player you, Permanent source, TriggeredWords words, bool sourceLeaves)
    {
        var commander = WatchedEntersOrAttacksEventGame.Designated(game, you, ZoneType.Hand);
        var amount = words.Doubler == you ? 2 : 1;
        AttackRevealFirstLandInstructionGame.Stock(game, you);
        game.Services.Zones.MoveCard(commander, ZoneType.Hand, ZoneType.Battlefield, you);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        var before = Snapshot.Of(game);
        var entry = CounterThenRevealFirstLandInstructionGame.Watch(game, you, source, amount);
        await game.ResolveAsync();
        entry(1);
        Check(game, you, words, [commander], before, Snapshot.Of(game), 1);
        Assert.Equal(amount, commander.Counters.Count(CounterType.PlusOnePlusOne));

        if (sourceLeaves) return;
        AttackRevealFirstLandInstructionGame.Stock(game, you);
        await new SelfAttackEventGame().Cause(game, you, commander, words.Trigger, () =>
        {
            var was = Snapshot.Of(game);
            var attack = CounterThenRevealFirstLandInstructionGame.Watch(game, you, source, amount);
            return times =>
            {
                attack(times);
                Check(game, you, words, [commander], was, Snapshot.Of(game), times);
                Assert.Equal(2 * amount, commander.Counters.Count(CounterType.PlusOnePlusOne));
            };
        });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var controller = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var changes = seat == controller ? firings : 0;
            Assert.Equal(was[seat].Library - changes, now[seat].Library);
            Assert.Equal(was[seat].Battlefield.Count + changes, now[seat].Battlefield.Count);
        }
    }
}
