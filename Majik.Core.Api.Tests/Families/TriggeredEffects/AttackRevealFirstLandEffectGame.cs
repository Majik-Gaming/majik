using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackRevealFirstLandEffectGame : TriggeredEffectGame
{
    internal override string Id => "attack-reveal-first-land";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", AttackRevealFirstLandInstructionGame.Example);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger.EndsWith(" attacks", StringComparison.Ordinal) && effect == Example.Effect
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        AttackRevealFirstLandInstructionGame.Stock(game, you);

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var controller = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var entries = seat == controller ? firings : 0;
            Assert.Equal(was[seat].Library - entries, now[seat].Library);
            Assert.Equal(was[seat].Battlefield.Count + entries, now[seat].Battlefield.Count);
        }
    }
}
