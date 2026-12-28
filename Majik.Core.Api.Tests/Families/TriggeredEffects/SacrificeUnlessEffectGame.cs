using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeUnlessEffectGame : TriggeredEffectGame
{
    internal override string Id => "sacrifice-unless";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "sacrifice it unless you pay {1}");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        const string middle = " unless you pay ";
        var cut = effect.IndexOf(middle, StringComparison.Ordinal);
        return cut >= 0 && effect[..cut] is "sacrifice ~" or "sacrifice it"
            && ManaCostFamily.IsFixedCost(effect[(cut + middle.Length)..].TrimEnd('.'))
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        foreach (var source in named)
            Assert.Equal(firings == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
    }
}
