using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapSourceEffectGame : TriggeredEffectGame
{
    internal override string Id => "tap-source";
    internal override (string Trigger, string Effect) Example => ("At the beginning of your upkeep", "tap ~");
    internal override TriggeredWords? Read(string trigger, string effect) => effect switch
    {
        "tap ~" => new(trigger, "~", 0, 0, [], null, 0, []) { Own = this },
        "you may tap ~" => new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, Optional = true },
        _ => null,
    };

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        if (firings > 0)
            Assert.All(named.Where(source => source.IsPresentOnBattlefield), source => Assert.True(source.IsTapped));
    }
}
