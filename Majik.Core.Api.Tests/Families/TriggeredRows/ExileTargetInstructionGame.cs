using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target ..." (CR 701.13a, 603.3d, 608.2b), with the victims of <see cref="DestroyTargetInstructionGame"/>.
/// </summary>
internal sealed class ExileTargetInstructionGame : TriggerInstructionGame
{
    private readonly Dictionary<TestGame, Permanent[]> _victims = [];

    internal override string Id => "exile-target";

    internal override IReadOnlyList<string> Words =>
    [
        "exile target creature", "exile target artifact", "exile up to one target artifact", "exile another target artifact",
        "exile target artifact an opponent controls", "you may exile target creature", "exile two target creatures",
        "exile up to two target creatures", "exile up to two target artifacts and/or enchantments",
        "exile target artifact until this permanent leaves the battlefield",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _victims[game] = DestroyTargetInstructionGame.Victims(game, you, head, words);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var stays = source.Zone;
        return times =>
        {
            var held = words.EndsWith(" leaves the battlefield", StringComparison.Ordinal);
            var exiled = held && source.Zone != ZoneType.Battlefield ? 0 : times * DestroyTargetInstructionGame.Picks(words);
            Assert.All(victims.Take(exiled), victim => Assert.Equal(ZoneType.Exile, victim.Zone));
            Assert.All(victims.Skip(exiled), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
            // A spell whose cast triggered this has resolved since (CR 608.3).
            Assert.Equal(stays == ZoneType.Stack ? ZoneType.Battlefield : stays, source.Zone);
        };
    }
}
