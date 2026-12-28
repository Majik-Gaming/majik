using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OptionalTopRevealLifeLossEffectGame : TriggeredEffectGame
{
    internal override string Id => OptionalTopRevealLifeLossRow.Name;

    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your end step", OptionalTopRevealLifeLossRow.Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == OptionalTopRevealLifeLossRow.Words ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Wear // Tear"]);
        for (var i = 0; i < 8; i++) game.Script(you).QueueYesNo(true);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Library, now[seat].Library);
            Assert.Equal(was[seat].Hand, now[seat].Hand);
            Assert.Equal(was[seat].Life - (seat == mine ? 0 : 3 * firings), now[seat].Life);
        }
    }
}
