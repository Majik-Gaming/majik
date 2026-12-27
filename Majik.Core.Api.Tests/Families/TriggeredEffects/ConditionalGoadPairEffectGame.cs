using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ConditionalGoadPairEffectGame : TriggeredEffectGame
{
    private const string Target = "target creature an opponent controls";
    private const string Start = "choose " + Target + ". ";
    private const string End = " are goaded for as long as you control ~";

    internal override string Id => "conditional-goad-pair";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", Start + "~ and that creature" + End);
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger == "When ~ enters" && effect is Start + "~ and that creature" + End or Start + "That creature and ~" + End
            ? new(trigger, Target, 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var target = Assert.Single(named);
        var goaded = game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(permanent => game.Game.IsGoadedBy(you, permanent)).ToArray();
        if (firings == 0 || was.Seats.Any(seat => seat.Exile > 0))
        {
            Assert.Empty(goaded);
            return;
        }

        Assert.Contains(target, goaded);
        Assert.Same(you, Assert.Single(goaded, permanent => permanent != target).Controller);
    }
}
