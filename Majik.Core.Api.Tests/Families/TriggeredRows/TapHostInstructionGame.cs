using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"tap enchanted ..." (CR 701.26a, 608.2h): the host, and no other permanent.</summary>
internal sealed class TapHostInstructionGame : TriggerInstructionGame
{
    internal override string Id => "tap-host";

    internal override IReadOnlyList<string> Words => ["tap enchanted creature", "tap enchanted permanent"];

    internal override bool Hosted(string words) => true;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => Tapped(game, source);

    internal static Action<int> Tapped(TestGame game, Permanent source)
    {
        var host = Assert.IsAssignableFrom<Permanent>(source.AttachedTo);
        Assert.False(host.IsTapped);
        var others = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(permanent => permanent != host && !permanent.IsTapped).ToArray();
        return times =>
        {
            Assert.Equal(times > 0, host.IsTapped);
            Assert.All(others, permanent => Assert.False(permanent.IsTapped));
        };
    }
}
