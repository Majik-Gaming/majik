using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealTopCastEffectGame : TriggeredEffectGame
{
    internal override string Id => "reveal-top-cast";

    internal override (string Trigger, string Effect) Example =>
        ("Whenever ~ enters or attacks", RevealTopCastInstructionGame.Counted);

    internal override TriggeredWords? Read(string trigger, string effect) => effect is
        RevealTopCastInstructionGame.Counted or RevealTopCastInstructionGame.Lesser or RevealTopCastInstructionGame.Odd
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Forest"]);
        for (var i = 0; i < 12; i++) game.Script(you).QueueFromRevealed((_, _) => null);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var taken = seat == mine ? firings : 0;
            Assert.Equal(was[seat].Library - taken, now[seat].Library);
            Assert.Equal(was[seat].Hand.Count + taken, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
